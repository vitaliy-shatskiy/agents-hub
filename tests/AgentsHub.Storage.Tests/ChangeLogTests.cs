using Microsoft.Data.Sqlite;

namespace AgentsHub.Storage.Tests;

public class ChangeLogTests
{
    private static readonly DateTimeOffset Created = new(2026, 1, 2, 3, 4, 5, 678, TimeSpan.Zero);

    private static Task<long> AddScopedAsync(TempHubDb db, long projectId, string name, CancellationToken ct)
    {
        return db.Writer.WriteAsync(ChangeContext.Hub, async (s, c) =>
        {
            var item = new TestScopedItem { OrgId = 7, ProjectId = projectId, Name = name, CreatedAt = Created };
            s.Db<TestEntityContext>().Scoped.Add(item);
            await s.Db<TestEntityContext>().SaveChangesAsync(c);
            return item.Id;
        }, ct);
    }

    private static Task<T> ReadLogAsync<T>(TempHubDb db, Func<SqliteConnection, CancellationToken, Task<T>> read,
        CancellationToken ct)
    {
        return db.Reader.ReadAsync<TestEntityContext, T>(
            (x, c) => read((SqliteConnection)x.Database.GetDbConnection(), c), ct);
    }

    [Fact]
    public async Task SinceAsync_FiltersByProject_PagesBySeq()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var a = await AddScopedAsync(db, 1, "a", ct);
        await AddScopedAsync(db, 2, "b", ct);
        var c1 = await AddScopedAsync(db, 1, "c", ct);
        var d = await AddScopedAsync(db, 1, "d", ct);

        var page1 = await ReadLogAsync(db, (c, t) => ChangeLogReader.SinceAsync(c, 1, 0, 2, t), ct);
        var page2 = await ReadLogAsync(db, (c, t) => ChangeLogReader.SinceAsync(c, 1, page1[^1].Seq, 2, t), ct);
        var all = await ReadLogAsync(db, (c, t) => ChangeLogReader.SinceAsync(c, null, 0, 10, t), ct);

        Assert.Equal([a, c1], page1.Select(r => r.EntityId));
        Assert.Equal([d], page2.Select(r => r.EntityId));
        Assert.All(page1.Concat(page2), r => Assert.Equal((7L, 1L), (r.OrgId, r.ProjectId)));
        Assert.Equal(4, all.Count);
        Assert.Equal(all.Select(r => r.Seq).Order(), all.Select(r => r.Seq));
    }

    [Fact]
    public async Task LatestAtAsync_ReturnsRowInForceAtInstant()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var t0 = db.Time.GetUtcNow();
        var id = await AddScopedAsync(db, 1, "a", ct);
        db.Time.Advance(TimeSpan.FromMinutes(1));
        await db.Writer.WriteAsync(ChangeContext.Owner, async (s, c) =>
        {
            var item = await s.Db<TestEntityContext>().Scoped.SingleAsync(x => x.Id == id, c);
            item.Name = "b";
            await s.Db<TestEntityContext>().SaveChangesAsync(c);
            return 0;
        }, ct);

        var before = await ReadLogAsync(db,
            (c, t) => ChangeLogReader.LatestAtAsync(c, "scoped", id, t0.AddMilliseconds(-1), t), ct);
        var mid = await ReadLogAsync(db, (c, t) => ChangeLogReader.LatestAtAsync(c, "scoped", id, t0.AddSeconds(30), t),
            ct);
        var after = await ReadLogAsync(db,
            (c, t) => ChangeLogReader.LatestAtAsync(c, "scoped", id, t0.AddMinutes(1), t), ct);

        Assert.Null(before);
        Assert.Equal(("create", t0), (mid?.Op, mid?.At ?? default));
        Assert.Equal("update", after?.Op);
    }

    [Fact]
    public async Task StatesAt_LatestRowPerId_OneQuery()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var t0 = db.Time.GetUtcNow();
        var a = await AddScopedAsync(db, 1, "a", ct);
        var b = await AddScopedAsync(db, 1, "b", ct);
        db.Time.Advance(TimeSpan.FromMinutes(1));
        var late = await AddScopedAsync(db, 1, "late", ct);
        foreach (var (id, name) in new[] { (a, "a2"), (a, "a3") })
            await db.Writer.WriteAsync(ChangeContext.Owner, async (s, c) =>
            {
                (await s.Db<TestEntityContext>().Scoped.SingleAsync(x => x.Id == id, c)).Name = name;
                await s.Db<TestEntityContext>().SaveChangesAsync(c);
                return 0;
            }, ct);
        var t1 = db.Time.GetUtcNow();

        var then = await ReadLogAsync(db,
            (c, t) => ChangeLogReader.StatesAtAsync(c, "scoped", [a, b, late, 999], t0, t), ct);
        var now = await ReadLogAsync(db, (c, t) => ChangeLogReader.StatesAtAsync(c, "scoped", [a, b, late], t1, t), ct);
        var none = await ReadLogAsync(db, (c, t) => ChangeLogReader.StatesAtAsync(c, "scoped", [], t1, t), ct);

        Assert.Equal([a, b], then.Keys.Order());
        Assert.Contains("\"name\":\"a\"", then[a].After, StringComparison.Ordinal);
        Assert.Equal([a, b, late], now.Keys.Order());
        Assert.Contains("\"name\":\"a3\"", now[a].After, StringComparison.Ordinal);
        Assert.Equal(now[a].Seq, (await db.LogAsync()).Where(r => r.EntityId == a).Max(r => r.Seq));
        Assert.Empty(none);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            ReadLogAsync(db,
                (c, t) => ChangeLogReader.StatesAtAsync(c, "scoped",
                    [.. Enumerable.Range(1, 1001).Select(i => (long)i)], t1, t), ct));
    }

    [Fact]
    public async Task LogRow_HoldsEntityName_ScopedIds_InstantsAsUnixMs()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await AddScopedAsync(db, 1, "a", ct);

        var row = Assert.Single(await db.LogAsync());

        Assert.Equal(("scoped", "hub", 7L, 1L), (row.Entity, row.Agent, row.OrgId, row.ProjectId));
        Assert.Null(row.Changed);
        Assert.Contains($"\"createdAt\":{Created.ToUnixTimeMilliseconds()}", row.After);
        Assert.Contains("\"revision\":1", row.After);
    }

    [Fact]
    public async Task Reads_InsideWriteScope_SeeOwnUncommittedRow()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;

        var (since, latest) = await db.Writer.WriteAsync(ChangeContext.Owner, async (s, c) =>
        {
            var item = new TestItem { Name = "a" };
            s.Db<TestEntityContext>().Items.Add(item);
            await s.Db<TestEntityContext>().SaveChangesAsync(c);
            return ((await ChangeLogReader.SinceAsync(s.Connection, null, 0, 10, c)).Count,
                (await ChangeLogReader.LatestAtAsync(s.Connection, "test", item.Id, s.Now, c))?.Op);
        }, ct);

        Assert.Equal((1, "create"), (since, latest));
    }

    [Fact]
    public async Task Reads_InsideHubReader_UseTheReadSnapshot()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var t0 = db.Time.GetUtcNow();
        var id = await db.InsertTestItemAsync("a");
        db.Time.Advance(TimeSpan.FromMinutes(1));

        var (sinceBefore, sinceAfter, latestAfter) = await ReadLogAsync(db, async (conn, c) =>
        {
            var before = (await ChangeLogReader.SinceAsync(conn, null, 0, 10, c)).Count; // starts the read snapshot
            await db.Writer.WriteAsync(ChangeContext.Owner, async (s, c2) =>
            {
                (await s.Db<TestEntityContext>().Items.SingleAsync(x => x.Id == id, c2)).Name = "b";
                await s.Db<TestEntityContext>().SaveChangesAsync(c2);
                return 0;
            }, c);
            return (before, (await ChangeLogReader.SinceAsync(conn, null, 0, 10, c)).Count,
                (await ChangeLogReader.LatestAtAsync(conn, "test", id, t0.AddMinutes(1), c))?.Op);
        }, ct);

        Assert.Equal((1, 1, "create"), (sinceBefore, sinceAfter, latestAfter));
        Assert.Equal(2, (await db.LogAsync()).Count); // committed, only outside the snapshot
    }

    [Fact]
    public async Task WriteId_SharedByTheRowsOfOneWrite_DistinctAcrossWrites()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await db.Writer.WriteAsync(ChangeContext.Hub, async (s, c) =>
        {
            s.Db<TestEntityContext>().Items.Add(new TestItem { Name = "a" });
            s.Db<TestEntityContext>().Scoped.Add(new TestScopedItem
            { OrgId = 1, ProjectId = 1, Name = "b", CreatedAt = Created });
            await s.Db<TestEntityContext>().SaveChangesAsync(c);
            return 0;
        }, ct);
        await db.InsertTestItemAsync("c");

        var rows = (await db.LogAsync()).Where(r => r.Entity is "test" or "scoped").ToList();
        var byWrite = await ReadLogAsync(db, (c, t) => ChangeLogReader.ByWritesAsync(c, [rows[0].WriteId!.Value], t),
            ct);

        Assert.Equal(3, rows.Count);
        Assert.Equal((rows[0].WriteId, rows[0].Seq), (rows[1].WriteId, rows[0].WriteId));
        Assert.True(rows[2].WriteId > rows[1].WriteId);
        Assert.Equal([rows[0].Seq, rows[1].Seq], byWrite.Select(r => r.Seq));
    }

    [Fact]
    public async Task RowsFor_UnionNewestFirst_BeforeSeq()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var a = await db.InsertTestItemAsync("a");
        await AddScopedAsync(db, 1, "s1", ct);
        var b = await db.InsertTestItemAsync("b");
        var s2 = await AddScopedAsync(db, 1, "s2", ct);
        await db.InsertTestItemAsync("c");
        IReadOnlyList<(string, IReadOnlyCollection<long>)> sets = [("test", [a, b]), ("scoped", [s2])];

        var all = await ReadLogAsync(db, (c, t) => ChangeLogReader.RowsForAsync(c, sets, null, 10, t), ct);
        var before = await ReadLogAsync(db, (c, t) => ChangeLogReader.RowsForAsync(c, sets, all[0].Seq, 1, t), ct);
        var owner = await ReadLogAsync(db, (c, t) => ChangeLogReader.RowsForAsync(c, sets, null, 10, t, "owner"), ct);
        var others = await ReadLogAsync(db, (c, t) => ChangeLogReader.RowsForAsync(c, sets, null, 10, t, "owner", true),
            ct);
        var count = await ReadLogAsync(db, (c, t) => ChangeLogReader.CountForAsync(c, sets, t), ct);

        Assert.Equal([("scoped", s2), ("test", b), ("test", a)], all.Select(r => (r.Entity, r.EntityId)));
        Assert.Equal([b], before.Select(r => r.EntityId));
        Assert.Equal([b, a], owner.Select(r => r.EntityId));
        Assert.Equal([s2], others.Select(r => r.EntityId));
        Assert.Equal(3, count);
    }
}