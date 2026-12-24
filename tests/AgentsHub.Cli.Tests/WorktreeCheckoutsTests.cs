using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary>Inside a linked git worktree the project directory is the same place in the main checkout; anywhere else, or for a <c>.git</c> file the worktree's metadata does not confirm, the directory as given.</summary>
[Trait("Category", "Integration")]
public sealed class WorktreeCheckoutsTests(WorktreeRepoFixture repo) : IClassFixture<WorktreeRepoFixture>, IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-wt-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    private (string Main, string Worktree) Repo()
    {
        return (repo.Main, repo.Worktree);
    }

    [Fact]
    public void MainCheckoutPath_InALinkedWorktree_TheSamePlaceInTheMainCheckout()
    {
        var (main, worktree) = Repo();
        var sub = repo.WorktreeSub;

        Assert.Equal(main, WorktreeCheckouts.MainCheckoutPath(worktree));
        Assert.Equal(Path.Combine(main, "src", "a"), WorktreeCheckouts.MainCheckoutPath(sub));
    }

    [Fact]
    public void Envelope_FromALinkedWorktree_KeepsItsCwd_AndCarriesTheMainCheckoutAsProjectDir()
    {
        var (main, worktree) = Repo();

        var inWorktree = CallerEnvelope.FromEnvironment(_ => null, worktree);
        var inMain = CallerEnvelope.FromEnvironment(_ => null, main);

        Assert.Equal((worktree, main), (inWorktree.Cwd, inWorktree.ProjectDir));
        Assert.Equal((main, ""), (inMain.Cwd, inMain.ProjectDir));
    }

    [Fact]
    public void MainCheckoutPath_TheMainCheckoutAFolderOutsideAnyRepoAndNone_AsGiven()
    {
        var (main, _) = Repo();
        var plain = Directory.CreateDirectory(Path.Combine(_root, "plain", "x")).FullName;

        Assert.Equal(main, WorktreeCheckouts.MainCheckoutPath(main));
        Assert.Equal(plain, WorktreeCheckouts.MainCheckoutPath(plain));
        Assert.Equal(FakeHub.Repo, WorktreeCheckouts.MainCheckoutPath(FakeHub.Repo));
        Assert.Equal("", WorktreeCheckouts.MainCheckoutPath(""));
    }

    [Fact]
    public void MainCheckoutPath_ACraftedGitFileNamingAnotherWorktreesMetadata_AsGiven()
    {
        var (main, _) = Repo();
        var crafted = Directory.CreateDirectory(Path.Combine(_root, "crafted")).FullName;
        File.WriteAllText(Path.Combine(crafted, ".git"), $"gitdir: {Path.Combine(main, ".git", "worktrees", "wt")}\n");

        Assert.Equal(crafted, WorktreeCheckouts.MainCheckoutPath(crafted));
    }

    [Fact]
    public void MainCheckoutPath_ACraftedGitFileWithItsOwnMetadata_AsGiven()
    {
        var (main, _) = Repo();
        var crafted = Directory.CreateDirectory(Path.Combine(_root, "crafted")).FullName;
        var admin = Directory.CreateDirectory(Path.Combine(_root, "fake", "worktrees", "crafted")).FullName;
        File.WriteAllText(Path.Combine(crafted, ".git"), $"gitdir: {admin}\n");
        File.WriteAllText(Path.Combine(admin, "commondir"), Path.Combine(main, ".git") + "\n");
        File.WriteAllText(Path.Combine(admin, "gitdir"), Path.Combine(crafted, ".git") + "\n");

        Assert.Equal(crafted, WorktreeCheckouts.MainCheckoutPath(crafted));
    }

    [Fact]
    public void MainCheckoutPath_AWorktreeThroughAJunction_TheMainCheckout()
    {
        var (main, worktree) = Repo();
        var link = Path.Combine(_root, "link");
        MemoryCardPathsTests.Junction(link, worktree);

        Assert.Equal(main, WorktreeCheckouts.MainCheckoutPath(link));
    }
}