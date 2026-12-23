namespace AgentsHub.Storage.Tests;

public sealed class SharedBuildTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetAsync_BuildThrewOnce_TheNextReadBuildsAgainAndKeepsTheResult()
    {
        var builds = 0;
        var shared = new SharedBuild<string>(_ => ++builds == 1
            ? Task.FromException<string>(new IOException("not readable yet"))
            : Task.FromResult("built"));

        await Assert.ThrowsAsync<IOException>(() => shared.GetAsync(Ct));
        Assert.Equal("built", await shared.GetAsync(Ct));
        Assert.Equal("built", await shared.GetAsync(Ct));

        Assert.Equal(2, builds);
    }

    [Fact]
    public async Task GetAsync_TwoCallersWhileTheBuildRuns_OneBuildBothGetItsResult()
    {
        var builds = 0;
        using var release = new SemaphoreSlim(0);
        var shared = new SharedBuild<string>(async _ =>
        {
            Interlocked.Increment(ref builds);
            await release.WaitAsync(Ct);
            return "built";
        });

        var first = shared.GetAsync(Ct);
        var second = shared.GetAsync(Ct);
        release.Release();

        Assert.Equal(["built", "built"], await Task.WhenAll(first, second));
        Assert.Equal(1, builds);
    }

    [Fact]
    public async Task GetAsync_OneCallerCancelled_TheSharedBuildGoesOnForTheOthers()
    {
        using var release = new SemaphoreSlim(0);
        var shared = new SharedBuild<string>(async _ =>
        {
            await release.WaitAsync(Ct);
            return "built";
        });
        using var cancelled = new CancellationTokenSource();

        var gone = Assert.ThrowsAnyAsync<OperationCanceledException>(() => shared.GetAsync(cancelled.Token));
        var waiting = shared.GetAsync(Ct);
        await cancelled.CancelAsync();
        await gone;
        release.Release();

        Assert.Equal("built", await waiting);
    }
}
