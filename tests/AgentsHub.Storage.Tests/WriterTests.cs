namespace AgentsHub.Storage.Tests;

public class WriterTests
{
    [Fact]
    public async Task FailedWork_RollsBackRowAndLog()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Writer.WriteAsync<int>(ChangeContext.Owner,
            async (s, c) =>
            {
                s.Db<TestEntityContext>().Items.Add(new TestItem { Name = "x" });
                await s.Db<TestEntityContext>().SaveChangesAsync(c);
                throw new InvalidOperationException("boom");
            }, ct));
        Assert.Equal(0, await db.ScalarAsync("SELECT count(*) FROM test_Item"));
        Assert.Equal(0, await db.ScalarAsync("SELECT count(*) FROM log_Change"));
        await db.InsertTestItemAsync("after");
        Assert.Equal(1, await db.ScalarAsync("SELECT count(*) FROM log_Change"));
    }

    [Fact]
    public async Task EveryMutation_WritesOneLogRow_WithProvenanceAndChangedFields()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var ctx = new ChangeContext("s-1", "personal", "m-1", "agent-1", null);
        var id = await db.Writer.WriteAsync(ctx, async (s, c) =>
        {
            var item = new TestItem { Name = "a" };
            s.Db<TestEntityContext>().Items.Add(item);
            await s.Db<TestEntityContext>().SaveChangesAsync(c);
            return item.Id;
        }, ct);
        await db.Writer.WriteAsync(ctx, async (s, c) =>
        {
            var item = await s.Db<TestEntityContext>().Items.SingleAsync(x => x.Id == id, c);
            item.Name = "b";
            await s.Db<TestEntityContext>().SaveChangesAsync(c);
            return 0;
        }, ct);
        var rows = await db.LogAsync();
        Assert.Equal(["create", "update"], rows.Select(r => r.Op));
        Assert.All(rows,
            r => Assert.Equal(("s-1", "personal", "m-1", "agent-1"), (r.Session, r.Account, r.Model, r.Agent)));
        Assert.Contains("\"old\":\"a\"", rows[1].Changed);
        Assert.Contains("\"name\":\"b\"", rows[1].After);
        Assert.Contains("\"revision\":2", rows[1].After);
    }

    [Fact]
    public async Task StaleRevision_IsConcurrencyConflict()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var id = await db.InsertTestItemAsync("a");
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => db.Writer.WriteAsync(ChangeContext.Owner,
            async (s, c) =>
            {
                var item = await s.Db<TestEntityContext>().Items.SingleAsync(x => x.Id == id, c);
                s.Db<TestEntityContext>().Entry(item).Property(x => x.Revision).OriginalValue = 99;
                item.Name = "b";
                await s.Db<TestEntityContext>().SaveChangesAsync(c);
                return 0;
            }, ct));
    }

    [Fact]
    public async Task HardDelete_IsRefused()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var id = await db.InsertTestItemAsync("a");
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Writer.WriteAsync(ChangeContext.Owner,
            async (s, c) =>
            {
                s.Db<TestEntityContext>().Items
                    .Remove(await s.Db<TestEntityContext>().Items.SingleAsync(x => x.Id == id, c));
                await s.Db<TestEntityContext>().SaveChangesAsync(c);
                return 0;
            }, ct));
    }

    [Fact]
    public async Task ConcurrentSubmitters_LogOrderEqualsCommitOrder_NoLostUpdate()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var id = await db.InsertTestItemAsync("0");
        await Parallel.ForAsync(0, 200, ct, async (_, c) => await db.Writer.WriteAsync(ChangeContext.Owner,
            async (s, c2) =>
            {
                var item = await s.Db<TestEntityContext>().Items.SingleAsync(x => x.Id == id, c2);
                item.Name = (int.Parse(item.Name) + 1).ToString();
                await s.Db<TestEntityContext>().SaveChangesAsync(c2);
                return 0;
            }, c));
        Assert.Equal(200,
            await db.ScalarAsync("SELECT CAST(Name AS INTEGER) FROM test_Item WHERE Id = $id", ("$id", id)));
        var revisions = (await db.LogAsync())
            .Select(r => JsonElement.Parse(r.After).GetProperty("revision").GetInt64()).ToList();
        Assert.Equal(Enumerable.Range(1, 201).Select(i => (long)i), revisions);
    }

    [Fact]
    public async Task SameIdempotencyKey_RunsWorkOnce_ReturnsFirstResult()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var ctx = ChangeContext.Owner with { IdempotencyKey = "01JAAAAAAAAAAAAAAAAAAAAAAA" };
        var runs = 0;

        Task<long> Work()
        {
            return db.Writer.WriteAsync(ctx, async (s, c) =>
            {
                runs++;
                var item = new TestItem { Name = "a" };
                s.Db<TestEntityContext>().Items.Add(item);
                await s.Db<TestEntityContext>().SaveChangesAsync(c);
                return item.Id;
            }, ct);
        }

        var first = await Work();
        Assert.Equal(first, await Work());
        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task FailedWorkWithKey_StoresNoKey_RetryRunsWork()
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var ctx = ChangeContext.Owner with { IdempotencyKey = "01JBBBBBBBBBBBBBBBBBBBBBBB" };
        var runs = 0;

        Task<long> Work(bool fail)
        {
            return db.Writer.WriteAsync(ctx, async (s, c) =>
            {
                runs++;
                var item = new TestItem { Name = "a" };
                s.Db<TestEntityContext>().Items.Add(item);
                await s.Db<TestEntityContext>().SaveChangesAsync(c);
                if (fail)
                    throw new InvalidOperationException("boom");
                return item.Id;
            }, ct);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => Work(true));
        Assert.Equal(0, await db.ScalarAsync("SELECT count(*) FROM sys_Idempotency"));
        var id = await Work(false);

        Assert.Equal(2, runs);
        Assert.Equal(1, await db.ScalarAsync("SELECT count(*) FROM test_Item"));
        Assert.Equal(id, await db.ScalarAsync("SELECT Id FROM test_Item"));
    }
}