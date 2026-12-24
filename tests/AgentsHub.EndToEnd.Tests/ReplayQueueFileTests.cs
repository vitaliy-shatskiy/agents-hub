using Grpc.Core;
using static AgentsHub.EndToEnd.Tests.ReplayKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Queue files the replay must leave alone, appends during a replay and failing lines.</summary>
public sealed class ReplayQueueFileTests
{
    [Fact]
    public async Task LinkedQueueFile_IsNeverReadRenamedOrDeleted()
    {
        await using var env = await CliTestEnv.CreateAsync();
        Assert.Equal(0, (await env.AghubAsync("add --title \"behind a link\"", true)).ExitCode);
        var queued = env.SnapshotQueue().Single();
        var link = Path.Combine(env.QueueDir, queued.Key);
        // a file outside the queue that a queue entry points at: replayed, it would create the task
        var target = Path.Combine(env.RepoDir, "elsewhere.jsonl");
        File.Move(link, target);
        try
        {
            File.CreateSymbolicLink(link, target);
        }
        catch (IOException ex)
        {
            Assert.Skip($"this process may not create symbolic links: {ex.Message}");
        }

        Assert.False(env.Replayer.HasWork());
        Assert.Equal((0, 0, 0, 0), Counts(await env.ReplayAsync()));

        Assert.Empty(await env.ListAsync());
        Assert.Equal(queued.Value, await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
        Assert.Equal([queued.Key], Directory.GetFiles(env.QueueDir).Select(Path.GetFileName), StringComparer.Ordinal);
        Assert.NotNull(new FileInfo(link).LinkTarget);
    }

    [Fact]
    public async Task LinkedSideFile_KeepsItsQueueFileUnreplayed()
    {
        await using var env = await CliTestEnv.CreateAsync();
        Assert.Equal(0, (await env.AghubAsync("note DM-999 --text \"no such task\"", true)).ExitCode);
        var queued = env.SnapshotQueue().Single();
        // the rejected line would be appended through this link
        var target = Path.Combine(env.RepoDir, "elsewhere.txt");
        await File.WriteAllTextAsync(target, "untouched", TestContext.Current.CancellationToken);
        try
        {
            File.CreateSymbolicLink(Path.Combine(env.QueueDir, queued.Key[..8] + ".rejected.jsonl"), target);
        }
        catch (IOException ex)
        {
            Assert.Skip($"this process may not create symbolic links: {ex.Message}");
        }

        Assert.Equal((0, 0, 0, 0), Counts(await env.ReplayAsync()));

        Assert.Equal("untouched", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        Assert.Contains(Directory.GetFiles(env.QueueDir),
            f => f.EndsWith(QueuedWrite.ClaimedSuffix, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AppendDuringReplay_IsNotLost()
    {
        await using var env = await CliTestEnv.CreateAsync();
        var claimed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Replayer.AfterClaim = async _ =>
        {
            claimed.TrySetResult();
            // the hold ignores the replay's token: the test resumes it
            await resume.Task.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
        };
        Assert.Equal(0, (await env.AghubAsync("add --title \"before the claim\"", true)).ExitCode);

        var first = env.ReplayAsync();
        await claimed.Task.WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);
        Assert.Equal(0, (await env.AghubAsync("add --title \"during the replay\"", true)).ExitCode);
        env.Replayer.AfterClaim = null;
        resume.SetResult();

        Assert.Equal((1, 0, 0, 1), Counts(await first));
        Assert.Equal((1, 0, 0, 1), Counts(await env.ReplayAsync()));
        Assert.Equal(["before the claim", "during the replay"],
            (await env.ListAsync()).Select(t => t.Title).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Empty(Directory.GetFiles(env.QueueDir));
    }

    [Fact]
    public async Task LineThatKeepsFailing_IsSetAsideOnItsThirdRun_AndTheLinesBehindItApply()
    {
        await using var env = await CliTestEnv.CreateAsync();
        var hits = 0;
        env.Replayer.BeforeApply = w =>
        {
            if (w.Payload is not AddRequest { Title: "poison" })
                return Task.CompletedTask;
            hits++;
            throw new InvalidOperationException("handler bug");
        };
        Assert.Equal(0, (await env.AghubAsync("add --title \"poison\"", true)).ExitCode);
        Assert.Equal(0, (await env.AghubAsync("add --title \"good\"", true)).ExitCode);

        for (var run = 1; run <= 2; run++)
        {
            // the run stops at the line and keeps the file, in order
            Assert.Equal(StatusCode.Internal, (await Assert.ThrowsAsync<RpcException>(env.ReplayAsync)).StatusCode);
            Assert.Empty(await env.ListAsync());
            Assert.Single(Directory.GetFiles(env.QueueDir, "*" + QueuedWrite.ClaimedSuffix));
            Assert.Empty(Directory.GetFiles(env.QueueDir, "*.rejected.jsonl"));
        }

        var third = await env.ReplayAsync();

        Assert.Equal(3, hits);
        Assert.Equal((1, 0, 1, 1), Counts(third));
        Assert.Equal(["good"], (await env.ListAsync()).Select(t => t.Title), StringComparer.Ordinal);
        var rejected = Assert.Single(await File.ReadAllLinesAsync(Assert.Single(Directory.GetFiles(env.QueueDir)), TestContext.Current.CancellationToken));
        Assert.Contains("poison", rejected);
        Assert.Contains("InvalidOperationException: handler bug", rejected);
    }

    [Fact]
    public async Task HubFault_StopsEveryRun_AndSetsNothingAside()
    {
        await using var env = await CliTestEnv.CreateAsync();
        env.Replayer.BeforeApply = _ => throw new IOException("the store is out of reach");
        Assert.Equal(0, (await env.AghubAsync("add --title \"waits\"", true)).ExitCode);

        for (var run = 1; run <= 4; run++)
            await Assert.ThrowsAsync<RpcException>(env.ReplayAsync);

        Assert.EndsWith(QueuedWrite.ClaimedSuffix, Assert.Single(Directory.GetFiles(env.QueueDir)));
        env.Replayer.BeforeApply = null;
        Assert.Equal((1, 0, 0, 1), Counts(await env.ReplayAsync()));
        Assert.Empty(Directory.GetFiles(env.QueueDir));
    }
}
