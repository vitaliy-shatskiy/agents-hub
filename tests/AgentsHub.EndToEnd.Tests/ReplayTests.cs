using System.Text.RegularExpressions;
using static AgentsHub.EndToEnd.Tests.ReplayKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Writes queued by the built <c>aghub</c> while the hub is down, replayed by the core.</summary>
public class ReplayTests
{
    [Fact]
    public async Task OfflineAddThenNote_ReplaysInOrder_PlaceholderResolves_AndMappingIsPushedOnce()
    {
        await using var
            env = await CliTestEnv.CreateAsync(); // TestHub + temp queue dir + seeded DM repo at env.RepoDir
        await env.StopHubAsync();
        var add = await env.AghubAsync("add --title \"offline task\"");
        Assert.Equal(0, add.ExitCode);
        var placeholder = Regex.Match(add.Stdout, @"DM-\?[a-z2-7]{6}").Value;
        Assert.Equal(0, (await env.AghubAsync($"note {placeholder} --text \"later\"")).ExitCode);
        await env.StartHubAsync(); // replays at start
        var show = await env.AghubAsync($"show {placeholder}");
        Assert.Contains("offline task", show.Stdout);
        Assert.Contains("later", show.Stdout);
        Assert.Equal([$"{placeholder} -> DM-1"], await env.HeartbeatLinesAsync(env.SessionKey));
        Assert.Empty(await env.HeartbeatLinesAsync(env.SessionKey));
    }

    [Fact]
    public async Task OfflineWrites_WithLowercaseIds_ReplayOntoTheTasks()
    {
        await using var env = await CliTestEnv.CreateAsync();
        Assert.Equal(0, (await env.AghubAsync("add --title \"online task\"")).ExitCode);
        await env.StopHubAsync();
        var add = await env.AghubAsync("add --title \"offline task\"");
        var placeholder = Regex.Match(add.Stdout, @"DM-\?[a-z2-7]{6}").Value;
        Assert.Equal(0, (await env.AghubAsync("note dm-1 --text \"queued one\"")).ExitCode);
        Assert.Equal(0, (await env.AghubAsync($"note dm{placeholder[2..]} --text \"queued two\"")).ExitCode);
        await env.StartHubAsync(); // replays at start
        Assert.Contains("queued one", (await env.AghubAsync("show DM-1")).Stdout);
        Assert.Contains("queued two", (await env.AghubAsync("show DM-2")).Stdout);
    }

    [Fact]
    public async Task ReplayTwice_AppliesOnce()
    {
        await using var env = await CliTestEnv.CreateAsync();
        await env.StopHubAsync();
        await env.AghubAsync("add --title \"once\"");
        var copy = env.SnapshotQueue(); // hub dies mid-replay: the file comes back
        await env.StartHubAsync();
        env.RestoreQueue(copy);
        await env.ReplayAsync();
        Assert.Single(await env.ListAsync(), t => t.Title == "once");
    }

    [Fact]
    public async Task InvalidLine_IsRejectedToSidecar_OthersApply()
    {
        await using var env = await CliTestEnv.CreateAsync();
        await env.StopHubAsync();
        await env.AghubAsync("add --title \"good\"");
        await env.AghubAsync("note DM-999 --text \"no such task\"");
        await env.StartHubAsync();
        Assert.Single(await env.ListAsync(), t => t.Title == "good");
        Assert.Contains("DM-999", File.ReadAllText(Directory.GetFiles(env.QueueDir, "*.rejected.jsonl").Single()));
    }

    [Fact]
    public async Task ResumedReplay_OfAClaimedFile_RejectsALineOnce()
    {
        await using var env = await CliTestEnv.CreateAsync();
        // queued against a pipe nobody serves, replayed by the running hub: the same first run as a restart's, without the restart
        await env.AghubAsync("note DM-999 --text \"no such task\"", true);
        var queued = env.SnapshotQueue().Single();
        await env.ReplayAsync(); // rejects the line and deletes the file
        // a run that died between the side file and the delete leaves the claimed file
        var claimed = $"{queued.Key[..8]}.01JAAAAAAAAAAAAAAAAAAAAAAA{QueuedWrite.ClaimedSuffix}";
        env.RestoreQueue(new Dictionary<string, byte[]> { [claimed] = queued.Value });

        Assert.Equal((0, 0, 1, 1), Counts(await env.ReplayAsync()));

        var rejected = File.ReadAllLines(Directory.GetFiles(env.QueueDir, "*.rejected.jsonl").Single());
        Assert.Single(rejected);
        Assert.Contains("DM-999", rejected[0]);
    }
}
