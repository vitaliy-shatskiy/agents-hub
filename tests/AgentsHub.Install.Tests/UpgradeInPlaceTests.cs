using System.Text.Json.Nodes;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes.Plan;
using AgentsHub.Install.Tests.Fakes.Upgrade;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.Tests;

/// <summary>
///     Upgrading an installed hub (Golden/live/*): registration, install log and journal are
///     read, every registered value is kept.
/// </summary>
public sealed class UpgradeInPlaceTests
{
    [Fact]
    public async Task LiveRegistrationAndInstallLog_ReadAndKept()
    {
        using var world = new UpgradeWorld();
        var log = Path.Join(GoldenMachine.DataDir, "install-log.json");
        var golden = string.Join('\n', GoldenMachine.Golden(@"live\install-log.json"));
        world.Fake.Files.AddFile(log, System.Text.Encoding.UTF8.GetBytes(golden));
        var goldenRows = (JsonNode.Parse(golden)?["grants"] as JsonArray ?? []).Select(r => r?["path"]?.GetValue<string>()).ToList();
        var from = world.Fake.Log.Calls.Count;

        var result = await world.RunAsync();

        Assert.True(result.Exit == 0, string.Join('\n', result.Lines));
        // the journal: read (absent on the live machine, so nothing to repair)
        Assert.Contains($"journal state {UpgradeWorld.BinDir}", world.CallsFrom(from), StringComparer.Ordinal);
        // the install log: every row reaches the grants as read
        var rows = world.Steps.GrantsLog?.Rows ?? throw new InvalidOperationException("the grants step did not run");
        Assert.Equal(40, rows.Count);
        Assert.Equal(goldenRows, rows.Select(r => (string?)r.Path), StringComparer.Ordinal);
        // the registration: every registered line kept, the account and the delayed automatic start unchanged
        var now = world.Environment();
        Assert.Empty(world.Golden.Environment.Except(now, StringComparer.Ordinal));
        Assert.DoesNotContain(now, l => l.StartsWith("Hub__Swap=", StringComparison.Ordinal));
        var service = world.Machine.Services.Query(HubService.Name) ?? throw new InvalidOperationException("no service");
        Assert.Equal(@".\aghub", service.StartName);
        Assert.True(service.DelayedAutoStart);
        Assert.Equal(2, world.Fake.Registry.ReadDword(RegisteredService.Key, "Start"));
        Assert.Equal(@".\aghub", world.Fake.Registry.ReadString(RegisteredService.Key, "ObjectName"));
        Assert.Equal(Path.Join(UpgradeWorld.Stage, "AgentsHub.Core.exe"), service.ImagePath);
    }
}
