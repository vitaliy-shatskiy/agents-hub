using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace AgentsHub.Install.Windows;

/// <summary>Which processes have a file open or loaded; the Restart Manager would answer the same, but not past 260 characters.</summary>
[SupportedOSPlatform("windows")]
internal static class FileHolders
{
    private const uint ReadAttributes = 0x80;
    private const int ProcessIdsUsingFile = 47; // FileProcessIdsUsingFileInformation
    private const int BufferBytes = 64 * 1024;

    /// <summary>Without this process. Throws <see cref="Win32Exception" /> when Windows cannot say.</summary>
    public static IReadOnlyList<FileHolder> Others(string file)
    {
        using var handle = EntryHandle.Open(file, ReadAttributes);
        var buffer = Marshal.AllocHGlobal(BufferBytes);
        try
        {
            var status = NativeMethods.NtQueryInformationFile(handle, out _, buffer, BufferBytes, ProcessIdsUsingFile);
            if (status != 0)
                throw new Win32Exception(NativeMethods.RtlNtStatusToDosError(status), $"who holds {file} is not known: 0x{status:X}");
            // a count, then the process ids, each the size of a pointer
            var count = Marshal.ReadInt32(buffer);
            return
            [
                .. Enumerable.Range(1, count).Select(i => (int)Marshal.ReadIntPtr(buffer, i * IntPtr.Size))
                    .Where(id => id != Environment.ProcessId).Select(id => new FileHolder(id, Name(id))),
            ];
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static string Name(int processId)
    {
        using var process = NativeFiles.OpenProcess(NativeFiles.ProcessQueryLimitedInformation, false, processId);
        var path = new char[32 * 1024];
        var length = path.Length;
        return !process.IsInvalid && NativeFiles.QueryFullProcessImageName(process, 0, path, ref length)
            ? Path.GetFileName(new string(path, 0, length))
            : "a program of Windows";
    }

    private static class NativeMethods
    {
        [DllImport("ntdll.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int NtQueryInformationFile(SafeFileHandle file, out IoStatus status, IntPtr buffer, int length, int infoClass);

        [DllImport("ntdll.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int RtlNtStatusToDosError(int status);

        /// <summary><c>IO_STATUS_BLOCK</c>.</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct IoStatus
        {
            public IntPtr Status;
            public IntPtr Information;
        }
    }
}
