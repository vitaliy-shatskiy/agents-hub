namespace AgentsHub.Install.Grants;

/// <summary>Path comparisons of the grant guard: full paths without a trailing separator, compared ignoring case.</summary>
internal static class GrantPaths
{
    /// <summary>The full path without a trailing separator (a drive root keeps its <c>C:\</c>).</summary>
    public static string Full(string path)
    {
        var full = Path.GetFullPath(path);
        return full.Length > 3 ? full.TrimEnd('\\') : full;
    }

    public static bool Same(string? a, string? b)
    {
        return a is not null && b is not null &&
               string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when <paramref name="path" /> is <paramref name="other" /> or a directory above it.</summary>
    public static bool IsOrContains(string path, string other)
    {
        var a = Path.GetFullPath(path).TrimEnd('\\');
        var b = Path.GetFullPath(other).TrimEnd('\\');
        return a.Equals(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>One holds the other, or they are one.</summary>
    public static bool Overlap(string a, string b)
    {
        return IsOrContains(a, b) || IsOrContains(b, a);
    }

    /// <summary>
    ///     True when the path names something but a local drive path by its prefix: <c>\\</c> or <c>//</c> (a share,
    ///     <c>\\?\</c>, <c>\\.\</c>), <c>\/</c> or <c>/\</c>, and the NT object forms <c>\??\</c> and <c>/??/</c>.
    /// </summary>
    public static bool NotLocalDrive(string path)
    {
        static bool Slash(char c)
        {
            return c is '\\' or '/';
        }

        return (path.Length >= 2 && Slash(path[0]) && Slash(path[1])) ||
               (path.Length >= 4 && Slash(path[0]) && path[1] == '?' && path[2] == '?' && Slash(path[3]));
    }

    /// <summary>The checks every configured path passes first; null when they pass.</summary>
    public static string? FormRefusal(string path)
    {
        if (path.Contains('%', StringComparison.Ordinal))
            return "names an environment variable, which the hub account expands differently: write the full path";
        if (NotLocalDrive(path))
            return @"not a local drive path (\\?\, \\.\, \??\, a share): write C:\...";
        if (!Path.IsPathFullyQualified(path))
            return "not a full path";
        return path.IndexOf(':', 2, StringComparison.Ordinal) >= 0 ? "names a stream (a colon after the drive): write the directory's path" : null;
    }

    /// <summary>True when the full path is a drive root.</summary>
    public static bool IsDriveRoot(string full)
    {
        var trimmed = full.TrimEnd('\\');
        return trimmed.Length <= 2 ||
               (Path.GetPathRoot(trimmed + Path.DirectorySeparatorChar) ?? "").TrimEnd('\\').Equals(trimmed, StringComparison.OrdinalIgnoreCase);
    }
}
