using System.IO.Enumeration;

namespace AgentsHub.TestSupport;

/// <summary>
///     Temp trees for tests. Git marks its object files read-only, and Windows refuses to delete a read-only file, so a
///     plain
///     <c>Directory.Delete(recursive: true)</c> fails there on a test repository.
/// </summary>
public static class TempDirs
{
    /// <summary>
    ///     Removes every link in the tree as a link, clears the read-only attribute of every file and directory under
    ///     <paramref name="path" />, then deletes the tree in one pass; a failure throws, nothing is retried. A missing tree
    ///     is no error. What a link points to is neither listed nor deleted.
    /// </summary>
    public static void DeleteTree(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var root = new DirectoryInfo(path);
        if (!root.Exists)
            return;
        if (root.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            root.Delete(); // the tree is itself a link: removed as a link, its target untouched
            return;
        }

        // .NET's recursive delete calls DeleteVolumeMountPoint on each junction, which a junction to a directory refuses with
        // ERROR_INVALID_PARAMETER after the junction is gone, so the first pass throws; a link removed as a link first avoids it
        foreach (var link in Walk(path, true).ToList())
            link.Delete();
        foreach (var entry in Entries(path))
            if (entry.Attributes.HasFlag(FileAttributes.ReadOnly))
                entry.Attributes &= ~FileAttributes.ReadOnly;
        Directory.Delete(path, true);
    }

    /// <summary>
    ///     Every file and directory under <paramref name="path" /> that the tree owns. A directory link (junction, symbolic
    ///     link)
    ///     is never entered and no link is listed: its target is not this tree's to change, and on Windows a recursive listing
    ///     follows a
    ///     link, so one that points back to an ancestor never ends.
    /// </summary>
    public static IEnumerable<FileSystemInfo> Entries(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Walk(path, false);
    }

    private static FileSystemEnumerable<FileSystemInfo> Walk(string path, bool links)
    {
        var options = new EnumerationOptions
        { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        return new FileSystemEnumerable<FileSystemInfo>(path, (ref e) => e.ToFileSystemInfo(), options)
        {
            ShouldIncludePredicate = (ref e) => e.Attributes.HasFlag(FileAttributes.ReparsePoint) == links,
            ShouldRecursePredicate = (ref e) => !e.Attributes.HasFlag(FileAttributes.ReparsePoint)
        };
    }
}