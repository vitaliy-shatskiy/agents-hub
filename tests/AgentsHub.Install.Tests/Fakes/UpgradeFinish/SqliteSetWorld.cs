using Microsoft.Data.Sqlite;

namespace AgentsHub.Install.Tests.Fakes.UpgradeFinish;

/// <summary>
///     A database set made by real SQLite in WAL mode, captured while the connection holds it. The set is only in the fake
///     files and its bytes on disk only at the probe path, so a read of the set instead of the probe copy cannot open.
/// </summary>
internal sealed class SqliteSetWorld : IDisposable
{
    public const string Leaf = "hub.db";

    private static readonly string[] Suffixes = ["", "-wal", "-shm"];

    private readonly string _folder = Directory.CreateTempSubdirectory("aghub-sqlite-").FullName;

    public FakeMachine Fake { get; } = new();

    /// <summary>In the fake files only.</summary>
    public string Set => Path.Join(_folder, "set");

    public string Root => Path.Join(_folder, "root");

    public void Dispose()
    {
        Directory.Delete(_folder, true);
    }

    /// <summary>
    ///     The <paramref name="walOnly" /> rows stay only in the -wal; the bytes are laid at
    ///     <c>&lt;<paramref name="probeRoot" />&gt;\probe</c> on disk.
    /// </summary>
    public void Arrange(IEnumerable<(int Seq, string Op)> checkpointed, IEnumerable<(int Seq, string Op)> walOnly, string probeRoot)
    {
        var made = Path.Join(_folder, $"made-{Guid.NewGuid():N}");
        Directory.CreateDirectory(made);
        var db = Path.Join(made, Leaf);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db, Pooling = false }.ToString()))
        {
            connection.Open();
            Execute(connection, "PRAGMA journal_mode = WAL; PRAGMA wal_autocheckpoint = 0;");
            Execute(connection, "CREATE TABLE log_Change (Seq INTEGER NOT NULL PRIMARY KEY, Op TEXT NOT NULL) STRICT");
            Insert(connection, checkpointed);
            Execute(connection, "PRAGMA wal_checkpoint(TRUNCATE)");
            Insert(connection, walOnly);
            // captured while the connection is open: its close would checkpoint the -wal into the database and delete it
            var probe = Path.Join(probeRoot, "probe");
            Directory.CreateDirectory(probe);
            foreach (var suffix in Suffixes.Where(s => File.Exists(db + s)))
            {
                var bytes = ReadShared(db + suffix);
                Fake.Files.AddFile(Path.Join(Set, Leaf + suffix), bytes);
                File.WriteAllBytes(Path.Join(probe, Leaf + suffix), bytes);
            }
        }

        Fake.Files.AddDirectory(probeRoot);
    }

    private static void Insert(SqliteConnection connection, IEnumerable<(int Seq, string Op)> rows)
    {
        using var transaction = connection.BeginTransaction();
        foreach (var (seq, op) in rows)
        {
            using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO log_Change (Seq, Op) VALUES ($seq, $op)";
            insert.Parameters.AddWithValue("$seq", seq);
            insert.Parameters.AddWithValue("$op", op);
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static byte[] ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
