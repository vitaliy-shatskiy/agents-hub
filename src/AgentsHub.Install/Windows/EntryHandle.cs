using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace AgentsHub.Install.Windows;

/// <summary>
///     Opens a file or directory as itself: a link is opened, never its target. Long paths take the <c>\\?\</c> form.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class EntryHandle
{
    public static string LongForm(string path)
    {
        if (path.Length < 240 || path.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            path.StartsWith(@"\\.\", StringComparison.Ordinal))
            return path;
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }

    /// <summary>Throws <see cref="Win32Exception" /> when it cannot be opened.</summary>
    public static SafeFileHandle Open(string path, uint access)
    {
        var handle = Create(path, access);
        if (!handle.IsInvalid)
            return handle;
        var error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        throw new Win32Exception(error, $"open {path}");
    }

    /// <summary>Null when it does not exist; any other failure throws.</summary>
    public static SafeFileHandle? OpenExisting(string path, uint access)
    {
        var handle = Create(path, access);
        if (!handle.IsInvalid)
            return handle;
        var error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        return error is NativeFiles.ErrorFileNotFound or NativeFiles.ErrorPathNotFound
            ? null
            : throw new Win32Exception(error, $"open {path}");
    }

    private static SafeFileHandle Create(string path, uint access)
    {
        return NativeFiles.CreateFile(LongForm(path), access, NativeFiles.ShareAll, IntPtr.Zero,
            NativeFiles.OpenExisting, NativeFiles.BackupSemantics | NativeFiles.OpenReparsePoint, IntPtr.Zero);
    }
}
