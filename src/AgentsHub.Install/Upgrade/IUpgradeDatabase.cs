using AgentsHub.Install.Schema;

namespace AgentsHub.Install.Upgrade;

/// <summary>SQLite reads of the upgrade, each on a copy, never on the live set.</summary>
public interface IUpgradeDatabase
{
    /// <summary>Read from a probe copy, so rows that are only in the -wal count.</summary>
    SnapshotRead ReadSnapshot(string directory, string leaf);

    /// <summary>Counts the <c>log_Change</c> rows above <paramref name="since" /> that are not <c>schema</c> rows, on a probe copy under <paramref name="probeRoot" />.</summary>
    AcceptedRows CountAccepted(string directory, string leaf, string probeRoot, long since);

    SchemaSnapshot Schema(string copy);

    TaskCountCheck TaskCount(string before, string after);
}
