using System.Collections.Concurrent;

namespace AgentsHub.Storage.Tests;

public sealed class HubWriterCommitTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Committed_RaisedOncePerTransaction_WithLastSeq()
    {
        await using var db = await TempHubDb.CreateAsync();
        var seen = new ConcurrentQueue<long>();
        db.Writer.Committed += seen.Enqueue;
        await db.Writer.WriteAsync(ChangeContext.Owner, async (s, c) =>
        {
            s.Db<TestEntityContext>().Items.AddRange(new TestItem { Name = "a" }, new TestItem { Name = "b" });
            await s.Db<TestEntityContext>().SaveChangesAsync(c);
            return 0;
        }, Ct);
        Assert.Equal([await db.ScalarAsync("SELECT max(Seq) FROM log_Change")], seen);
        Assert.Equal(2, await db.ScalarAsync("SELECT count(*) FROM log_Change"));
    }

    [Fact]
    public async Task ChangeFeed_RollbackNotPublished()
    {
        await using var db = await TempHubDb.CreateAsync();
        var seen = new ConcurrentQueue<long>();
        db.Writer.Committed += seen.Enqueue;
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Writer.WriteAsync<int>(ChangeContext.Owner,
            async (s, c) =>
            {
                s.Db<TestEntityContext>().Items.Add(new TestItem { Name = "x" });
                await s.Db<TestEntityContext>().SaveChangesAsync(c);
                throw new InvalidOperationException("boom");
            }, Ct));
        Assert.Empty(seen);
        await db.InsertTestItemAsync("after");
        Assert.Single(seen);
    }

    [Fact]
    public async Task Committed_HandlerThrows_WriteStillSucceeds()
    {
        await using var db = await TempHubDb.CreateAsync();
        var later = new ConcurrentQueue<long>();
        db.Writer.Committed += _ => throw new InvalidOperationException("a broken subscriber");
        db.Writer.Committed += later.Enqueue;
        var id = await db.InsertTestItemAsync("kept");
        Assert.True(id > 0);
        Assert.Equal(1, await db.ScalarAsync("SELECT count(*) FROM test_Item"));
        Assert.Single(later);
    }

    [Fact]
    public async Task StaleRevision_Conflict_CarriesStoredRevision()
    {
        await using var db = await TempHubDb.CreateAsync();
        var id = await db.InsertTestItemAsync("first");
        await db.Writer.WriteAsync(ChangeContext.Owner, async (s, c) =>
        {
            var item = await s.Db<TestEntityContext>().Items.SingleAsync(x => x.Id == id, c);
            item.Name = "second";
            await s.Db<TestEntityContext>().SaveChangesAsync(c);
            return 0;
        }, Ct);
        var stored = await db.ScalarAsync("SELECT Revision FROM test_Item WHERE Id = $id", ("$id", id));
        var conflict = await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            db.Writer.WriteAsync(ChangeContext.Owner, async (s, c) =>
            {
                // the caller's stale copy, attached as read before the second write
                var stale = new TestItem { Id = id, Name = "first", Revision = stored - 1 };
                s.Db<TestEntityContext>().Items.Attach(stale);
                stale.Name = "lost";
                await s.Db<TestEntityContext>().SaveChangesAsync(c);
                return 0;
            }, Ct));
        Assert.Equal(id, conflict.Id);
        Assert.Equal(stored, conflict.CurrentRevision);
        Assert.Equal(1,
            await db.ScalarAsync("SELECT count(*) FROM test_Item WHERE Name = 'second'"));
    }

    [Fact]
    public async Task Committed_NoLogRow_NoEvent()
    {
        await using var db = await TempHubDb.CreateAsync();
        var seen = new ConcurrentQueue<long>();
        db.Writer.Committed += seen.Enqueue;
        // a transaction writing only sys_Idempotency: the work writes nothing, its key is recorded
        await db.Writer.WriteAsync(ChangeContext.Owner with { IdempotencyKey = "k-1" }, (_, _) => Task.FromResult(0),
            Ct);
        Assert.Equal(1, await db.ScalarAsync("SELECT count(*) FROM sys_Idempotency"));
        Assert.Empty(seen);
    }
}