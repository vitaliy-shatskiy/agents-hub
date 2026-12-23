using Microsoft.Data.Sqlite;

namespace AgentsHub.Storage.Tests;

public class ConnectionTests
{
    private static readonly (string Pragma, object Value)[] HubPragmas =
    [
        ("journal_mode", "wal"),
        ("synchronous", 2L), // FULL
        ("foreign_keys", 1L),
        ("busy_timeout", 5000L),
        ("cache_size", -8000L)
    ];

    private static List<(string, object)> Pragmas(SqliteConnection c)
    {
        return
        [
            .. HubPragmas.Select(p =>
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = "PRAGMA " + p.Pragma;
                return (p.Pragma, cmd.ExecuteScalar()!);
            })
        ];
    }

    [Fact]
    public async Task WriterAndReaderConnections_CarryTheHubPragmas()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;

        var writer =
            await db.Writer.WriteAsync(ChangeContext.Owner, (s, _) => Task.FromResult(Pragmas(s.Connection)), ct);
        var reader = await db.Reader.ReadAsync<TestEntityContext, List<(string, object)>>(
            (x, _) => Task.FromResult(Pragmas((SqliteConnection)x.Database.GetDbConnection())), ct);

        Assert.Equal(HubPragmas, writer);
        Assert.Equal(HubPragmas, reader);
    }

    // a read context has no change-log interceptor, so its connection must refuse writes: the writer is the only write path
    [Fact]
    public async Task SaveChanges_ThroughTheReader_IsRefused_NoRowNoLog()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.Reader.ReadAsync<TestEntityContext, int>((x, c) =>
        {
            x.Items.Add(new TestItem { Name = "sneaked" });
            return x.SaveChangesAsync(c);
        }, ct));

        Assert.Equal(8, Assert.IsType<SqliteException>(ex.InnerException).SqliteErrorCode); // SQLITE_READONLY
        Assert.Equal(0, await db.ScalarAsync("SELECT count(*) FROM test_Item"));
        Assert.Equal(0, await db.ScalarAsync("SELECT count(*) FROM log_Change"));
    }
}