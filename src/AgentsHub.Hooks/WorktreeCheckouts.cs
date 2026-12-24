using AgentsHub.Paths;

namespace AgentsHub.Hooks;

/// <summary>
///     The directory the hub resolves a project from: inside a linked git worktree, the same place in the main checkout,
///     so the worktree gets the repository's project; else the directory as given. Resolved on the caller's side, since
///     the hub's service account cannot read a <c>.git</c> under the user's profile. No git process (hook budget): a
///     <c>.git</c> file counts only when its metadata lies in <c>&lt;common&gt;\worktrees</c> and links back to that very
///     file, so a crafted one cannot borrow another repository's project.
/// </summary>
public static class WorktreeCheckouts
{
    /// <summary>Git writes these files as one short line; a bigger one is not git's.</summary>
    private const long MaxFileBytes = 4096;

    private const string GitDirPrefix = "gitdir:";

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static string MainCheckoutPath(string dir)
    {
        ArgumentNullException.ThrowIfNull(dir);
        try
        {
            return Map(dir) ?? dir;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException)
        {
            // An unreadable or odd path resolves by the directory itself.
            return dir;
        }
    }

    private static string? Map(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Path.IsPathFullyQualified(dir))
            return null;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
        // A share or a network drive may answer only after seconds.
        if (!MemoryCardPaths.OnFixedDrive(full))
            return null;
        for (var top = full; top is not null; top = Path.GetDirectoryName(top))
        {
            var dotGit = Path.Combine(top, ".git");
            if (Directory.Exists(dotGit))
                return null;
            if (File.Exists(dotGit))
                return MainCheckout(dotGit) is { } main
                    ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetRelativePath(top, full), main))
                    : null;
        }

        return null;
    }

    /// <summary>
    ///     The main checkout of the linked worktree whose <c>.git</c> file this is; null when git's metadata does not confirm
    ///     it (a submodule, a bare repository's worktree, a crafted file).
    /// </summary>
    private static string? MainCheckout(string dotGit)
    {
        var worktree = Path.GetDirectoryName(dotGit)!; // dotGit is <dir>\.git
        if (Line(dotGit) is not { } link || !link.StartsWith(GitDirPrefix, StringComparison.Ordinal))
            return null;
        var admin = Path.TrimEndingDirectorySeparator(Path.GetFullPath(link[GitDirPrefix.Length..].Trim(), worktree));
        if (Line(Path.Combine(admin, "commondir")) is not { } commonLink)
            return null;
        var common = Path.TrimEndingDirectorySeparator(Path.GetFullPath(commonLink, admin));
        if (!Same(Path.GetDirectoryName(admin), Path.Combine(common, "worktrees")))
            return null;
        if (Line(Path.Combine(admin, "gitdir")) is not { } back || !SameFile(Path.GetFullPath(back, admin), dotGit))
            return null;
        return string.Equals(Path.GetFileName(common), ".git", PathComparison) ? Path.GetDirectoryName(common) : null;
    }

    /// <summary>The first line of a small file; null when it is missing, empty or not small.</summary>
    private static string? Line(string file)
    {
        var info = new FileInfo(file);
        if (!info.Exists || info.Length > MaxFileBytes)
            return null;
        using var reader = info.OpenText();
        return reader.ReadLine()?.Trim() is { Length: > 0 } line ? line : null;
    }

    private static bool Same(string? a, string b)
    {
        return a is not null && string.Equals(Path.TrimEndingDirectorySeparator(a),
            Path.TrimEndingDirectorySeparator(b), PathComparison);
    }

    /// <summary>Equal as written, or once every junction on both is resolved (a worktree reached through a junction).</summary>
    private static bool SameFile(string a, string b)
    {
        return Same(a, b) || Same(RealPaths.Resolve(a), RealPaths.Resolve(b));
    }
}