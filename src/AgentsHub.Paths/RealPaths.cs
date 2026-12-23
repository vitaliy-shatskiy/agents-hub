namespace AgentsHub.Paths;

/// <summary>
///     A path with every junction or symbolic link on it resolved (D100): two directory entries that reach one file give
///     one real path, so the file is one card.
/// </summary>
public static class RealPaths
{
    private const int MaxLinks = 40;

    public static string Resolve(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full)!;
        var current = root;
        var parts = full[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        var hops = 0;
        foreach (var part in parts)
        {
            current = Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            while (info.LinkTarget is not null)
            {
                if (++hops > MaxLinks)
                    throw new IOException($"{path}: more than {MaxLinks} links");
                var target = info.ResolveLinkTarget(true);
                if (target is null)
                    break;
                current = Path.GetFullPath(target.FullName);
                info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            }
        }

        return current;
    }
}