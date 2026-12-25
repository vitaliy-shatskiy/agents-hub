using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;

namespace AgentsHub.TestSupport;

/// <summary>
/// Takes the wait for the disk out of every SQLite commit of this test process. The hub commits with
/// <c>synchronous=FULL</c>, one <c>FlushFileBuffers</c> of about 3 ms per commit; it matters only when the PC loses
/// power, which no test shows. The pragma and SQLite's own code stay as in production: only that Windows call of its
/// file layer answers at once.
/// </summary>
public static class NoDiskFlush
{
    // sqlite3_vfs on 64-bit Windows, since version 3: iVersion at 0, xSetSystemCall at 144, xGetSystemCall at 152
    private const int SetSystemCallOffset = 144;
    private const int GetSystemCallOffset = 152;
    private const int VersionWithSystemCalls = 3;

    private static readonly Lazy<bool> Applied = new(Replace);

    /// <summary>Called by every fixture that opens a test database; false where there is no such call to replace.</summary>
    /// <exception cref="InvalidOperationException">SQLite's file layer did not take the replacement.</exception>
    public static bool Apply()
    {
        return Applied.Value;
    }

    private static bool Replace()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            return false;
        // sets up the native library before it is asked anything
        RuntimeHelpers.RunClassConstructor(typeof(SqliteConnection).TypeHandle);
        var sqlite = NativeLibrary.Load("e_sqlite3", typeof(NoDiskFlush).Assembly, null);
        var vfs = Marshal.GetDelegateForFunctionPointer<FindVfs>(NativeLibrary.GetExport(sqlite, "sqlite3_vfs_find"))(0);
        if (vfs == 0 || Marshal.ReadInt32(vfs) < VersionWithSystemCalls)
            throw new InvalidOperationException("SQLite's file layer offers no system call to replace");
        var set = Marshal.GetDelegateForFunctionPointer<SetSystemCall>(Marshal.ReadIntPtr(vfs, SetSystemCallOffset));
        var get = Marshal.GetDelegateForFunctionPointer<GetSystemCall>(Marshal.ReadIntPtr(vfs, GetSystemCallOffset));
        // the same signature (a handle in, an int out) and not zero for a file, which SQLite reads as "flushed"; a system
        // function, never a managed callback: SQLite also calls it while the runtime shuts down
        var answersAtOnce = NativeLibrary.GetExport(NativeLibrary.Load("kernel32.dll"), "GetFileType");
        var name = Marshal.StringToCoTaskMemUTF8("FlushFileBuffers");
        try
        {
            if (get(vfs, name) == 0 || set(vfs, name, answersAtOnce) != 0 || get(vfs, name) != answersAtOnce)
                throw new InvalidOperationException("SQLite refused to replace FlushFileBuffers");
        }
        finally
        {
            Marshal.FreeCoTaskMem(name);
        }

        return true;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint FindVfs(nint name);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SetSystemCall(nint vfs, nint name, nint function);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint GetSystemCall(nint vfs, nint name);
}
