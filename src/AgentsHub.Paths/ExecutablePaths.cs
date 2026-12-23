namespace AgentsHub.Paths;

/// <summary>
///     Where an executable named without a folder lives. A process start by bare name also searches the working
///     directory, so a <c>git.exe</c> planted in a repository would run: children are started by the path this gives.
/// </summary>
public static class ExecutablePaths
{
    /// <summary>
    ///     The full path of <paramref name="name" /> from the fully qualified PATH folders (empty and relative entries are
    ///     skipped); a full path as it is; null when none holds it. On Windows a name without an extension means <c>.exe</c>.
    /// </summary>
    public static string? OnPath(string name, string? path)
    {
        return OnPath(name, path, ".exe");
    }

    /// <summary>
    ///     <see cref="OnPath(string, string?)" /> with Windows' extension rule: a name without an extension is tried with
    ///     each extension of <paramref name="pathExt" /> (PATHEXT, <c>;</c>-separated) in order, folder by folder, so a
    ///     <c>.cmd</c> shim is found; a name with an extension, or any name off Windows, is tried as it is.
    /// </summary>
    public static string? OnPath(string name, string? path, string? pathExt)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (Path.IsPathFullyQualified(name))
            return name;
        string[] files = OperatingSystem.IsWindows() && !Path.HasExtension(name)
            ? [.. (pathExt ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(e => name + e)]
            : [name];
        return (path ?? "").Split(Path.PathSeparator).Select(d => d.Trim().Trim('"')).Where(Path.IsPathFullyQualified)
            .SelectMany(d => files.Select(f => Path.Combine(d, f))).FirstOrDefault(File.Exists);
    }
}
