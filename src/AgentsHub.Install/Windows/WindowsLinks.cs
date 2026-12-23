using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgentsHub.Install.Machine;
using Microsoft.Win32.SafeHandles;
using static AgentsHub.Install.Windows.NativeFiles;

namespace AgentsHub.Install.Windows;

/// <summary>
///     <see cref="ILinks" /> on reparse points opened as themselves. A junction is replaced in one step by a rename with
///     <c>REPLACE_IF_EXISTS | POSIX_SEMANTICS</c>.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsLinks : ILinks
{
    private const uint MountPointTag = 0xA0000003, SymbolicLinkTag = 0xA000000C;
    private const uint CloudFilesTag = 0x9000001A, CloudFilesMask = 0xFFFF0FFF;
    private const int MaximumReparseData = 16 * 1024;

    public LinkFacts? Read(string path)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        if (!attributes.HasFlag(FileAttributes.ReparsePoint))
            return null;
        var tag = Tag(path);
        var kind = tag switch
        {
            MountPointTag => LinkKind.Junction,
            SymbolicLinkTag => LinkKind.SymbolicLink,
            _ when (tag & CloudFilesMask) == CloudFilesTag => LinkKind.CloudFiles,
            _ => LinkKind.Other,
        };
        FileSystemInfo info = attributes.HasFlag(FileAttributes.Directory) ? new DirectoryInfo(path) : new FileInfo(path);
        return new LinkFacts(path, kind, kind is LinkKind.Junction or LinkKind.SymbolicLink ? info.LinkTarget : null);
    }

    public string? FinalPath(string path)
    {
        // followed on purpose: the path the system resolves to, links on the way included
        using var handle = CreateFile(EntryHandle.LongForm(path), 0, ShareAll, IntPtr.Zero, OpenExisting,
            BackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
            return null;
        var buffer = new char[32 * 1024];
        var length = GetFinalPathNameByHandle(handle, buffer, buffer.Length, 0);
        if (length <= 0 || length >= buffer.Length)
            return null;
        var final = new string(buffer, 0, length);
        if (final.StartsWith(@"\\?\UNC\", StringComparison.Ordinal))
            return @"\\" + final[8..];
        return final.StartsWith(@"\\?\", StringComparison.Ordinal) ? final[4..] : final;
    }

    public void CreateJunction(string link, string target)
    {
        _ = Directory.CreateDirectory(link);
        try
        {
            using var handle = EntryHandle.Open(link, GenericWrite);
            SetMountPoint(handle, Path.GetFullPath(target));
        }
        catch
        {
            Directory.Delete(link);
            throw;
        }
    }

    public void ReplaceJunction(string replacement, string link)
    {
        using var handle = EntryHandle.Open(replacement, NativeFiles.Delete);
        var name = @"\??\" + Path.GetFullPath(link);
        var bytes = name.Length * sizeof(char);
        // FILE_RENAME_INFO: Flags at 0, RootDirectory at 8, FileNameLength at 16, FileName at 20
        var size = 24 + bytes;
        var info = Marshal.AllocHGlobal(size);
        try
        {
            for (var i = 0; i < size; i++)
                Marshal.WriteByte(info, i, 0);
            Marshal.WriteInt32(info, 0, (int)(RenameReplaceIfExists | RenamePosixSemantics));
            Marshal.WriteInt32(info, 16, bytes);
            Marshal.Copy(name.ToCharArray(), 0, info + 20, name.Length);
            if (!SetFileInformationByHandle(handle, FileRenameInfoEx, info, (uint)size))
                throw new Win32Exception(Marshal.GetLastPInvokeError(), $"rename {replacement} over {link}");
        }
        finally
        {
            Marshal.FreeHGlobal(info);
        }
    }

    public void Delete(string link)
    {
        var attributes = File.GetAttributes(link);
        if (!attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException($"{link} is no link: not deleted");
        // removing the link itself: a junction's or a directory link's target is never entered
        if (attributes.HasFlag(FileAttributes.Directory))
            Directory.Delete(link);
        else
            File.Delete(link);
    }

    private static uint Tag(string path)
    {
        using var handle = EntryHandle.Open(path, 0);
        var buffer = Marshal.AllocHGlobal(MaximumReparseData);
        try
        {
            if (!DeviceIoControl(handle, FsctlGetReparsePoint, IntPtr.Zero, 0, buffer, MaximumReparseData, out _,
                    IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastPInvokeError(), $"FSCTL_GET_REPARSE_POINT {path}");
            return (uint)Marshal.ReadInt32(buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>A mount-point reparse buffer: tag, data length, then the substitute (<c>\??\target</c>) and print names.</summary>
    private static void SetMountPoint(SafeFileHandle handle, string target)
    {
        var substitute = @"\??\" + target;
        var print = target;
        var substituteBytes = substitute.Length * sizeof(char);
        var printBytes = print.Length * sizeof(char);
        var pathBytes = substituteBytes + sizeof(char) + printBytes + sizeof(char);
        var dataLength = 8 + pathBytes;
        var size = 8 + dataLength;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            for (var i = 0; i < size; i++)
                Marshal.WriteByte(buffer, i, 0);
            Marshal.WriteInt32(buffer, 0, unchecked((int)MountPointTag));
            Marshal.WriteInt16(buffer, 4, checked((short)dataLength));
            Marshal.WriteInt16(buffer, 8, 0);
            Marshal.WriteInt16(buffer, 10, checked((short)substituteBytes));
            Marshal.WriteInt16(buffer, 12, checked((short)(substituteBytes + sizeof(char))));
            Marshal.WriteInt16(buffer, 14, checked((short)printBytes));
            Marshal.Copy(substitute.ToCharArray(), 0, buffer + 16, substitute.Length);
            Marshal.Copy(print.ToCharArray(), 0, buffer + 16 + substituteBytes + sizeof(char), print.Length);
            if (!DeviceIoControl(handle, FsctlSetReparsePoint, buffer, size, IntPtr.Zero, 0, out _, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "FSCTL_SET_REPARSE_POINT");
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
