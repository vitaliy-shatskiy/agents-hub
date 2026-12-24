using System.ComponentModel;
using System.Diagnostics;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Windows;

/// <summary>
///     <see cref="IFiles" /> on <see cref="File" /> and <see cref="Directory" />, whose attribute reads, listings and
///     recursive deletes take a link as itself.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsFiles : IFiles
{
    private const int ErrorFileExists = unchecked((int)0x80070050);

    public FileFacts? Stat(string path)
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

        var directory = attributes.HasFlag(FileAttributes.Directory);
        FileSystemInfo info = directory ? new DirectoryInfo(path) : new FileInfo(path);
        return new FileFacts(path, directory, attributes.HasFlag(FileAttributes.ReparsePoint),
            directory ? 0 : ((FileInfo)info).Length, new DateTimeOffset(info.CreationTimeUtc), new DateTimeOffset(info.LastWriteTimeUtc));
    }

    public IReadOnlyList<string> List(string directory)
    {
        return Directory.GetFileSystemEntries(directory);
    }

    public byte[] Read(string path)
    {
        return File.ReadAllBytes(path);
    }

    public void WriteAtomic(string path, ReadOnlySpan<byte> content)
    {
        var temporary = $"{path}.tmp-{Guid.NewGuid():N}";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(content);
                stream.Flush(true);
            }

            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    public bool TryCreateNew(string path, ReadOnlySpan<byte> content)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(content);
            stream.Flush(true);
            return true;
        }
        catch (IOException ex) when (ex.HResult == ErrorFileExists)
        {
            return false;
        }
    }

    public void CreateDirectory(string path)
    {
        _ = Directory.CreateDirectory(path);
    }

    public void Delete(string path)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.Directory))
            Directory.Delete(path); // a directory link: the link only
        else
            File.Delete(path);
    }

    public void DeleteTree(string path)
    {
        if (IsDirectoryLink(path))
        {
            Directory.Delete(path);
            return;
        }

        // .NET's recursive delete removes a junction and then throws (the DeleteVolumeMountPoint it calls refuses a junction
        // to a directory), and it refuses a read-only entry: both are cleared first
        foreach (var entry in LinksAndReadOnly(path).ToList())
            ClearForDelete(entry);
        Directory.Delete(path, true);
    }

    public TreeRemoval RemoveTree(string path)
    {
        return new WindowsTreeRemoval(this, WindowsTreeRemoval.DeleteAtRestart).Remove(path);
    }

    public void Move(string source, string destination)
    {
        if (File.GetAttributes(source).HasFlag(FileAttributes.Directory))
            Directory.Move(source, destination);
        else
            File.Move(source, destination, false);
    }

    public void Copy(string source, string destination)
    {
        File.Copy(source, destination, false);
    }

    public long FreeBytes(string path)
    {
        if (!NativeFiles.GetDiskFreeSpaceEx(path, out var free, out _, out _))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), $"GetDiskFreeSpaceEx {path}");
        return free;
    }

    public string? ProductVersion(string path)
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(path).ProductVersion;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    /// <summary>From the listing alone; no link is entered, an unlistable directory is skipped.</summary>
    private static FileSystemEnumerable<FileSystemInfo> LinksAndReadOnly(string path)
    {
        var options = new EnumerationOptions
        { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.None };
        return new FileSystemEnumerable<FileSystemInfo>(path, (ref e) => e.ToFileSystemInfo(), options)
        {
            ShouldIncludePredicate = (ref e) => (e.Attributes & (FileAttributes.ReparsePoint | FileAttributes.ReadOnly)) != FileAttributes.None,
            ShouldRecursePredicate = (ref e) => !e.Attributes.HasFlag(FileAttributes.ReparsePoint),
        };
    }

    /// <summary>A read-only directory only loses the attribute.</summary>
    private static void ClearForDelete(FileSystemInfo entry)
    {
        try
        {
            if (!entry.Attributes.HasFlag(FileAttributes.ReadOnly))
                entry.Delete();
            else if (entry is DirectoryInfo && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                entry.Attributes &= ~FileAttributes.ReadOnly;
            else
                DeleteReadOnly(entry.FullName);
        }
        catch (Exception ex) when (PortFailure.Is(ex))
        {
            // gone meanwhile, or the recursive delete meets it again and its error surfaces
            Trace.TraceInformation($"{entry.FullName} left to the recursive delete: {ex.Message}");
        }
    }

    /// <summary>
    ///     Deletes with the read-only attribute left on: attributes belong to the file, and a hard link outside the tree is the
    ///     same file.
    /// </summary>
    private static void DeleteReadOnly(string path)
    {
        using var handle = EntryHandle.OpenExisting(path, NativeFiles.Delete);
        if (handle is null)
            return;
        var flags = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            Marshal.WriteInt32(flags, NativeFiles.DispositionDelete | NativeFiles.DispositionPosixSemantics | NativeFiles.DispositionIgnoreReadOnly);
            if (!NativeFiles.SetFileInformationByHandle(handle, NativeFiles.FileDispositionInfoEx, flags, sizeof(int)))
                throw new Win32Exception(Marshal.GetLastPInvokeError(), $"delete {path}");
        }
        finally
        {
            Marshal.FreeHGlobal(flags);
        }
    }

    private static bool IsDirectoryLink(string path)
    {
        return new DirectoryInfo(path) is { Exists: true, LinkTarget: not null };
    }
}
