using System.Globalization;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Schema;
using AgentsHub.Storage;
using Microsoft.Data.Sqlite;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     The upgrade's SQLite reads. A set is read from a probe copy, opened normally so that WAL recovery applies the -wal
///     (never immutable=1, which ignores it), and never on the set itself, which stays byte for byte as it is.
/// </summary>
public sealed class SqliteUpgradeDatabase(IFiles files) : IUpgradeDatabase
{
    public SnapshotRead ReadSnapshot(string directory, string leaf)
    {
        return Probe(directory, leaf, directory, connection =>
        {
            using var check = connection.CreateCommand();
            check.CommandText = "PRAGMA quick_check";
            var quick = Text(check.ExecuteScalar());
            using var seq = connection.CreateCommand();
            seq.CommandText = "SELECT ifnull(max(Seq), 0) FROM log_Change";
            return new SnapshotRead(quick, long.Parse(Text(seq.ExecuteScalar()), CultureInfo.InvariantCulture));
        });
    }

    public AcceptedRows CountAccepted(string directory, string leaf, string probeRoot, long since)
    {
        return Probe(directory, leaf, probeRoot, connection =>
        {
            using var count = connection.CreateCommand();
            count.CommandText =
                "SELECT count(*) || ' ' || ifnull(min(Seq), 0) || ' ' || ifnull(max(Seq), 0) FROM log_Change WHERE Seq > $since AND Op <> 'schema'";
            count.Parameters.AddWithValue("$since", since);
            var row = Text(count.ExecuteScalar()).Split(' ');
            return new AcceptedRows(long.Parse(row[0], CultureInfo.InvariantCulture), long.Parse(row[1], CultureInfo.InvariantCulture),
                long.Parse(row[2], CultureInfo.InvariantCulture));
        });
    }

    public SchemaSnapshot Schema(string copy)
    {
        return SchemaReader.Read(copy);
    }

    public TaskCountCheck TaskCount(string before, string after)
    {
        return Install.Schema.TaskCount.Compare(before, after);
    }

    private T Probe<T>(string directory, string leaf, string probeRoot, Func<SqliteConnection, T> read)
    {
        var probe = Path.Join(probeRoot, "probe");
        if (files.Stat(probe) is not null)
            files.DeleteTree(probe);
        files.CreateDirectory(probe);
        try
        {
            // the set as one: never a -wal or -shm apart from its database
            foreach (var suffix in SwapSnapshot.Suffixes.Where(s => files.Stat(Path.Join(directory, leaf + s)) is { IsDirectory: false }))
                files.Copy(Path.Join(directory, leaf + suffix), Path.Join(probe, leaf + suffix));
            using var connection = DatabaseCopy.OpenProbe(Path.Join(probe, leaf));

            return read(connection);
        }
        finally
        {
            files.DeleteTree(probe);
        }
    }

    private static string Text(object? value)
    {
        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
    }
}
