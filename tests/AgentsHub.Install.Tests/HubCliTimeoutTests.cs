using AgentsHub.Install.Tests.Fakes.Upgrade;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.Tests;

/// <summary>The preflight child is killed after 600 s; the backup and the reads after the swap wait as long as they take.</summary>
public sealed class HubCliTimeoutTests
{
    [Fact]
    public async Task Upgrade_PreflightKilledAfter600s_BackupAndReadsWaitAsLongAsTheyTake()
    {
        using var world = new UpgradeWorld();

        var result = await world.RunAsync();

        Assert.True(result.Exit == 0, string.Join('\n', result.Lines));
        var requests = world.Fake.Processes.Requests;
        var preflight = Assert.Single(requests, r => r.Arguments is ["preflight", "--data", ..]);
        Assert.Equal(TimeSpan.FromSeconds(600), preflight.Timeout);
        Assert.Equal(HubPreflight.Timeout, preflight.Timeout);
        var unbounded = requests.Where(r => r.Arguments is ["backup", "--now", "--json"] or ["projects"] or ["list", "--limit", "1"]).ToList();
        Assert.Contains(unbounded, r => r.Arguments is ["backup", ..]);
        Assert.Contains(unbounded, r => r.Arguments is ["projects"]);
        Assert.All(unbounded, r => Assert.Null(r.Timeout));
    }
}
