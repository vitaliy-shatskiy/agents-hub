using AgentsHub.Core;
using Microsoft.Extensions.Configuration;
using Path = System.IO.Path;

namespace AgentsHub.Site.Tests;

public sealed partial class AgentUsageQueryTests
{
    private static AgentUsageOptions From(Dictionary<string, string?> values)
    {
        return AgentUsageOptions.From(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
    }

    [Fact]
    public void Options_read_the_snapshot_and_the_task()
    {
        var snapshot = Path.Combine(_tmp, "owner", "agent-usage.json");
        var options = From(new Dictionary<string, string?>(StringComparer.Ordinal)
        { ["AgentUsage:Snapshot"] = snapshot, ["AgentUsage:Task"] = " AgentsHubUsageExport " });
        Assert.Equal(snapshot, options.Snapshot);
        Assert.Equal("AgentsHubUsageExport", options.ExportTask);
        Assert.Null(From(new Dictionary<string, string?>(StringComparer.Ordinal) { ["AgentUsage:Task"] = " " }).ExportTask);
        Assert.Null(From(new Dictionary<string, string?>(StringComparer.Ordinal)).ExportTask);
    }

    [Fact]
    public async Task Exporter_SnapshotOrExporterUnset_FeatureOff_NoProfilePath()
    {
        var off = From(new Dictionary<string, string?>(StringComparer.Ordinal)
        { ["AgentUsage:Snapshot"] = " ", ["AgentUsage:Exporter"] = "" });
        Assert.Null(off.Snapshot);
        Assert.Null(off.Exporter);
        var unset = Executor(off, new FakeTimeProvider(Now));
        Assert.Equal("MISSING", (await RunAsync(unset, Read)).GetProperty("agentUsage").GetProperty("state").GetString());
        Assert.Equal("no snapshot is configured (AgentUsage:Snapshot): agent usage is off",
            (await RunAsync(unset, Refresh)).GetProperty("refreshAgentUsage").GetProperty("error").GetString());

        await File.WriteAllTextAsync(Snapshot, SnapshotJson("2026-10-12T11:50:00Z"), Ct);
        var readOnly = From(new Dictionary<string, string?>(StringComparer.Ordinal) { ["AgentUsage:Snapshot"] = Snapshot });
        Assert.Null(readOnly.Exporter);
        var executor = Executor(readOnly, new FakeTimeProvider(Now));
        Assert.Equal("OK", (await RunAsync(executor, Read)).GetProperty("agentUsage").GetProperty("state").GetString());
        Assert.Equal("no exporter is configured (AgentUsage:Exporter or AgentUsage:Task): the snapshot is not refreshed",
            (await RunAsync(executor, Refresh)).GetProperty("refreshAgentUsage").GetProperty("error").GetString());

        var exporter = Path.Combine(_tmp, "export.js");
        Assert.Equal(exporter,
            From(new Dictionary<string, string?>(StringComparer.Ordinal) { ["AgentUsage:Exporter"] = exporter }).Exporter);
    }
}
