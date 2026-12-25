using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AgentsHub.TestSupport;

/// <summary>Links a test needs on disk, made by the system call itself: never a <c>cmd.exe</c> per link.</summary>
public static class TestLinks
{
    private const uint GenericWrite = 0x40000000, OpenExisting = 3;
    private const uint OpenAsLink = 0x00200000, OpenFolder = 0x02000000;
    private const uint SetReparsePoint = 0x000900A4, MountPointTag = 0xA0000003;

    /// <summary>A directory link: a junction on Windows (no privilege needed), a symbolic link elsewhere.</summary>
    public static void Junction(string link, string target)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(target);
        if (Path.Exists(link))
            throw new IOException($"{link} exists");
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        var data = MountPoint(folder);
        Directory.CreateDirectory(link);
        using var handle = CreateFileW(link, GenericWrite, 0, 0, OpenExisting, OpenAsLink | OpenFolder, 0);
        if (handle.IsInvalid || !DeviceIoControl(handle, SetReparsePoint, data, data.Length, 0, 0, out _, 0))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), $"junction {link} -> {folder}");
    }

    /// <summary>A second name of the file <paramref name="target" /> (Windows).</summary>
    public static void HardLink(string link, string target)
    {
        if (!CreateHardLinkW(link, target, 0))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), $"hard link {link} -> {target}");
    }

    /// <summary>REPARSE_DATA_BUFFER of a mount point: the path the system follows, then the one it shows.</summary>
    private static byte[] MountPoint(string folder)
    {
        var (followed, shown) = (Encoding.Unicode.GetBytes(@"\??\" + folder), Encoding.Unicode.GetBytes(folder));
        var data = new byte[16 + followed.Length + 2 + shown.Length + 2];
        BinaryPrimitives.WriteUInt32LittleEndian(data, MountPointTag);
        ushort[] header =
        [
            checked((ushort)(data.Length - 8)), 0, 0, checked((ushort)followed.Length),
            checked((ushort)(followed.Length + 2)), checked((ushort)shown.Length)
        ];
        for (var i = 0; i < header.Length; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4 + i * 2), header[i]);
        followed.CopyTo(data, 16);
        shown.CopyTo(data, 16 + followed.Length + 2);
        return data;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint mode,
        uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle file, uint code, byte[] input, int inputSize,
        nint output, int outputSize, out int returned, nint overlapped);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string link, string target, nint security);
}
