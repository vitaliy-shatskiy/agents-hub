using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

public sealed class WorktreeRepoFixture : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-wt-repo-").FullName;

    public WorktreeRepoFixture()
    {
        Main = Directory.CreateDirectory(Path.Combine(_root, "main")).FullName;
        Git(Main, "init", "-q", "-b", "main");
        Git(Main, "commit", "-q", "--allow-empty", "-m", "first");
        Worktree = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "elsewhere")).FullName, "wt");
        Git(Main, "worktree", "add", "-q", "--detach", Worktree, "main");
        WorktreeSub = Directory.CreateDirectory(Path.Combine(Worktree, "src", "a")).FullName;
    }

    public string Main { get; }

    public string Worktree { get; }

    public string WorktreeSub { get; }

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private static void Git(string cwd, params string[] args)
    {
        var (code, output, error) = TestGit.Run("git", cwd, ["-c", "user.name=t", "-c", "user.email=t@t", .. args]);
        Assert.True(code == 0, $"git {string.Join(' ', args)}: {output}{error}");
    }
}