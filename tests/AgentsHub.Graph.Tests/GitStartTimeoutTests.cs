using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>A start-up check that ran out of time is not cached: the next ask tries again.</summary>
[Trait("Category", "Integration")]
public sealed class GitStartTimeoutTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-git-start-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    [Fact]
    public async Task StartAsync_CheckTimedOutOnce_ChecksAgainOnTheNextAsk()
    {
        if (GitOnPath.Value is null)
            Assert.Skip("git is not installed here");
        var git = GitTestContainer.Process(GitOnPath.Value, Path.Combine(_root, "git-scratch"));
        git.StartupTimeout = TimeSpan.FromMilliseconds(1);

        var first = await git.StartAsync(TestContext.Current.CancellationToken);
        git.StartupTimeout = GitProcess.Timeout;
        var second = await git.StartAsync(TestContext.Current.CancellationToken);

        Assert.Contains("within", first, StringComparison.Ordinal);
        Assert.Null(second);
    }
}
