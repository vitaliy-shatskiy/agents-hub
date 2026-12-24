using System.Globalization;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace AgentsHub.Storage.Tests;

public sealed class PoolingTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("aghub-pool-").FullName;

    // a file still held here fails the test: every test lets go of what it opened
    public void Dispose()
    {
        Directory.Delete(_dir, true);
    }

    private HubDbOptions NewDb()
    {
        return new HubDbOptions { Path = Path.Combine(_dir, $"{Guid.NewGuid():N}.db") };
    }

    private static long Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void DeleteFiles(HubDbOptions o)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            File.Delete(o.Path + suffix);
    }

    [Fact]
    public void Open_ReusedConnection_GetsTheHubPragmasAgain()
    {
        var db = NewDb();
        using (var first = HubDb.Open(db, false))
        {
            // a temp table lives on the connection: it marks the one the pool hands out next
            Exec(first, "CREATE TEMP TABLE pool_marker (x)");
            Exec(first, "PRAGMA foreign_keys=OFF; PRAGMA busy_timeout=1");
        }

        using var second = HubDb.Open(db, false);

        Assert.Equal(0, Scalar(second, "SELECT count(*) FROM temp.pool_marker"));
        Assert.Equal(1, Scalar(second, "PRAGMA foreign_keys"));
        Assert.Equal(5000, Scalar(second, "PRAGMA busy_timeout"));
        second.Close();
        HubDb.Release(db);
        DeleteFiles(db);
    }

    // a raw BEGIN left open by the last user must not reach the next one (foreign keys off inside it, no new transaction)
    [Fact]
    public void Open_ReusedConnectionLeftInATransaction_ComesBackRolledBack()
    {
        var db = NewDb();
        using (var c = HubDb.Open(db, false))
        {
            Exec(c, "CREATE TABLE p (id INTEGER PRIMARY KEY); CREATE TABLE ch (p INTEGER REFERENCES p(id))");
        }

        using (var left = HubDb.Open(db, false))
        {
            Exec(left, "BEGIN; PRAGMA foreign_keys=OFF; INSERT INTO p VALUES (1)");
        }

        using var next = HubDb.Open(db, false);

        Assert.Equal(0, Scalar(next, "SELECT count(*) FROM p"));
        Assert.Equal(1, Scalar(next, "PRAGMA foreign_keys"));
        Assert.Throws<SqliteException>(() => Exec(next, "INSERT INTO ch VALUES (42)"));
        using (var tx = next.BeginTransaction())
        {
            tx.Rollback();
        }

        next.Close();
        HubDb.Release(db);
        DeleteFiles(db);
    }

    [Fact]
    public async Task ReaderRead_ReturnsItsConnectionToThePool_WithAnEmptyPageCache()
    {
        var db = NewDb();
        using (var c = HubDb.Open(db, false))
        {
            Exec(c,
                "CREATE TABLE big (b BLOB); WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 500) INSERT INTO big SELECT randomblob(4000) FROM n");
        }

        var ct = TestContext.Current.CancellationToken;
        Assert.True(
            await new HubReader(db).ReadAsync((c, _) => Task.FromResult(Scalar(c, "SELECT sum(length(b)) FROM big")),
                ct) > 1_000_000);

        using var next = HubDb.Open(db, true);

        Assert.Equal(0, raw.sqlite3_db_status(next.Handle, raw.SQLITE_DBSTATUS_CACHE_USED, out var used, out _, 0));
        Assert.True(used < 100_000, $"page cache of the reused reader: {used} bytes");
        next.Close();
        HubDb.Release(db);
        DeleteFiles(db);
    }

    [Fact]
    public void Release_IdlePooledConnections_FileCanBeDeleted()
    {
        var db = NewDb();
        using (var c = HubDb.Open(db, false))
        {
            Exec(c, "CREATE TABLE t (x); INSERT INTO t VALUES (1)");
        }

        using (var r = HubDb.Open(db, true))
        {
            Assert.Equal(1, Scalar(r, "SELECT count(*) FROM t"));
        }

        Assert.Throws<IOException>(() => File.Delete(db.Path));
        HubDb.Release(db);

        DeleteFiles(db);
        Assert.False(File.Exists(db.Path));
    }

    [Fact]
    public void Release_WhileAConnectionIsInUse_ItIsClosedOnDispose_NotPooled()
    {
        var db = NewDb();
        var c = HubDb.Open(db, false);
        Exec(c, "CREATE TABLE t (x)");

        HubDb.Release(db);
        c.Dispose();

        DeleteFiles(db);
        Assert.False(File.Exists(db.Path));
    }

    [Fact]
    public async Task WriterDispose_ReleasesTheFile_ReadersIncluded()
    {
        var db = NewDb();
        using (var c = HubDb.Open(db, false))
        {
            Exec(c, "CREATE TABLE t (x); INSERT INTO t VALUES (1)");
        }

        var writer = new HubWriter(db, TimeProvider.System);
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal(1,
            await new HubReader(db).ReadAsync((c, _) => Task.FromResult(Scalar(c, "SELECT count(*) FROM t")), ct));

        await writer.DisposeAsync();

        DeleteFiles(db);
        Assert.False(File.Exists(db.Path));
    }

    [Fact]
    public async Task Backup_WithPooledConnectionsOpen_CopyVerifiedAndHasTheWalRows()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await db.InsertTestItemAsync("a");
        await db.InsertTestItemAsync("b");
        Assert.Equal(2, await db.ScalarAsync("SELECT count(*) FROM test_Item"));
        using var held = HubDb.Open(db.Options, true);
        var backups = Path.Combine(_dir, "backups");

        var result = await HubBackup.CreateAsync(db.Options, backups, new Dictionary<string, string>(),
            TimeProvider.System, ct);

        Assert.True(result.Verified, string.Join("; ", result.Problems));
        Assert.True(File.Exists(result.Path));
        Assert.Empty(Directory.EnumerateFiles(backups, "*.tmp"));
        var copy = new HubDbOptions { Path = result.Path };
        using (var c = HubDb.Open(copy, true))
        {
            Assert.Equal(2, Scalar(c, "SELECT count(*) FROM test_Item"));
        }

        HubDb.Release(copy);
        File.Delete(result.Path);
        Assert.False(File.Exists(result.Path));
    }
}