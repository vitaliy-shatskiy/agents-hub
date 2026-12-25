namespace AgentsHub.Graph.Tests;

/// <summary>A <c>.git</c> folder with the entries the hub checks before it asks git, written without git. It holds no commit.</summary>
internal static class GitSkeleton
{
    public static string Make(string repo)
    {
        var git = Directory.CreateDirectory(Path.Combine(repo, ".git")).FullName;
        foreach (var folder in new[] { "objects/info", "objects/pack", "objects/ab", "refs/heads" })
            Directory.CreateDirectory(Path.Combine(git, folder));
        File.WriteAllText(Path.Combine(git, "HEAD"), "ref: refs/heads/main\n");
        File.WriteAllText(Path.Combine(git, "config"), "[core]\n\trepositoryformatversion = 0\n");
        return repo;
    }
}
