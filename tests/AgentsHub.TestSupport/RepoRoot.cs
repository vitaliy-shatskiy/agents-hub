namespace AgentsHub.TestSupport;

public static class RepoRoot
{
    /// <summary>The nearest ancestor of the test binaries holding <c>AgentsHub.slnx</c>.</summary>
    public static string Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "AgentsHub.slnx")))
                return dir.FullName;
        throw new InvalidOperationException($"AgentsHub.slnx not found above {AppContext.BaseDirectory}");
    }
}