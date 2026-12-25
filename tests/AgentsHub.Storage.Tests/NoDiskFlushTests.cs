namespace AgentsHub.Storage.Tests;

/// <summary>Every test database stands on this: the test process does not wait for the disk, and the hub's own setting stays.</summary>
[Trait("Category", "Integration")]
public sealed class NoDiskFlushTests
{
    // only SQLite's own library shows that its file layer took the replacement: Apply throws when it did not
    [Fact]
    public async Task Apply_SqliteTakesIt_TheWriterStillAsksForAFullSync()
    {
        await using var db = await TempHubDb.CreateAsync();

        Assert.Equal(OperatingSystem.IsWindows(), NoDiskFlush.Apply());
        Assert.Equal(2, await db.Writer.WriteAsync(ChangeContext.Owner, async (s, ct) =>
        {
            await using var cmd = s.Connection.CreateCommand();
            cmd.Transaction = s.Transaction;
            cmd.CommandText = "PRAGMA synchronous";
            return (long)(await cmd.ExecuteScalarAsync(ct))!;
        }, TestContext.Current.CancellationToken)); // 2 = FULL
    }
}
