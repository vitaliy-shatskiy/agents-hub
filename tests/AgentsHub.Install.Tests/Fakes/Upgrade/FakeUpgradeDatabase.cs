using AgentsHub.Install.Schema;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.Tests.Fakes.Upgrade;

/// <summary>The database reads as arranged, each recorded in the machine's call log.</summary>
internal sealed class FakeUpgradeDatabase(CallLog log) : IUpgradeDatabase
{
    private static readonly SchemaSnapshot Empty = new(new Dictionary<string, SchemaEntry>(StringComparer.OrdinalIgnoreCase));

    public AcceptedRows Accepted { get; set; } = new(0, 0, 0);

    public SnapshotRead ReadSnapshot(string directory, string leaf)
    {
        log.Read($"db snapshot {directory}");
        return new SnapshotRead("ok", 10);
    }

    public AcceptedRows CountAccepted(string directory, string leaf, string probeRoot, long since)
    {
        log.Read($"db accepted {directory} since {since}");
        return Accepted;
    }

    public SchemaSnapshot Schema(string copy)
    {
        log.Read($"db schema {copy}");
        return Empty;
    }

    public TaskCountCheck TaskCount(string before, string after)
    {
        log.Read($"db tasks {before} {after}");
        return new TaskCountCheck(5, 5, null);
    }
}
