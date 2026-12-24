namespace AgentsHub.Hooks;

/// <summary>
///     <c>%LOCALAPPDATA%\AgentsHub\capsule\&lt;project key or _&gt;.txt</c>: the last capsule a session start received per
///     project, printed as stale while the hub cannot be reached. A file's last write time is its capsule's time.
/// </summary>
public sealed class CapsuleCache(string directory)
{
    /// <summary>The file name of a capsule outside any registered project.</summary>
    private const string NoProject = "_";

    /// <summary>The cache of this environment; null without <c>LOCALAPPDATA</c>.</summary>
    public static CapsuleCache? For(Func<string, string?> env)
    {
        return env("LOCALAPPDATA") is { Length: > 0 } local
            ? new CapsuleCache(Path.Combine(local, "AgentsHub", "capsule"))
            : null;
    }

    public string PathFor(string? projectKey)
    {
        return Path.Combine(directory, (string.IsNullOrEmpty(projectKey) ? NoProject : projectKey) + ".txt");
    }

    /// <summary>Replaces the capsule of <paramref name="projectKey" /> whole, so a reader never sees half of it.</summary>
    public void Write(string? projectKey, string capsule)
    {
        Directory.CreateDirectory(directory);
        var path = PathFor(projectKey);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temp, capsule);
        File.Move(temp, path, true);
    }

    /// <summary>The cached capsule of <paramref name="projectKey" /> and when it was written; null when none is cached.</summary>
    public (string Capsule, DateTimeOffset WrittenAt)? Read(string? projectKey)
    {
        var path = PathFor(projectKey);
        if (!File.Exists(path))
            return null;
        return (File.ReadAllText(path), File.GetLastWriteTimeUtc(path));
    }
}