using AgentsHub.Ubt.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Ubt.Tests;

public class InvariantTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task HardDeleteOfATask_IsRefused_TheRowAndItsLogStay()
    {
        await using var h = await UbtTestHost.CreateAsync();
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, Ct);
        var logged = (await h.LogAsync()).Count;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => h.Db.Writer.WriteAsync(ChangeContext.Owner,
            async (s, c) =>
            {
                var db = s.Db<UbtDbContext>();
                db.Tasks.Remove(await db.Tasks.SingleAsync(c));
                return await db.SaveChangesAsync(c);
            }, Ct));

        Assert.Contains("hard delete of task", ex.Message);
        Assert.Equal(1, await h.Db.ScalarAsync("SELECT count(*) FROM ubt_Task"));
        Assert.Equal(logged, (await h.LogAsync()).Count);
    }

    [Fact]
    public async Task RemovedLinkLabelAndDroppedTask_StayAsRows_EachLoggedAsAnUpdate()
    {
        await using var h = await UbtTestHost.CreateAsync();
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a", Labels: ["infra"]), ChangeContext.Owner, Ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "b"), ChangeContext.Owner, Ct);
        var link = await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), "related", ChangeContext.Owner,
            Ct);
        var before = (await h.LogAsync()).Count;

        await h.Ubt.RemoveLinkAsync(link, ChangeContext.Owner, Ct);
        await h.Ubt.SetLabelAsync(new TaskRef("DM-1"), "infra", false, ChangeContext.Owner, Ct);
        await h.Ubt.SetStatusAsync(new TaskRef("DM-2"), ItemStatus.Dropped, null, "not needed", ChangeContext.Owner,
            Ct);

        Assert.Equal((1L, 1L),
            (await h.Db.ScalarAsync("SELECT count(*) FROM ubt_Link"),
                await h.Db.ScalarAsync("SELECT IsRemoved FROM ubt_Link")));
        Assert.Equal((1L, 1L),
            (await h.Db.ScalarAsync("SELECT count(*) FROM ubt_TaskLabel"),
                await h.Db.ScalarAsync("SELECT IsRemoved FROM ubt_TaskLabel")));
        Assert.Equal(2, await h.Db.ScalarAsync("SELECT count(*) FROM ubt_Task"));
        Assert.Equal(ItemStatus.Dropped, (await h.Ubt.GetTaskAsync(new TaskRef("DM-2"), Ct)).Status);
        var after = (await h.LogAsync()).Skip(before).ToList();
        Assert.Equal(["link", "task-label", "task"], after.Select(r => r.Entity));
        Assert.All(after, r => Assert.Equal("update", r.Op));
    }

    [Fact]
    public void StoredStatuses_AreTheSevenDecided_BlockedIsNotOne()
    {
        Assert.Equal(["open", "in_progress", "waiting", "deferred", "watch", "done", "dropped"],
            ItemStatusConverter.AllTexts);
    }

    [Theory]
    [InlineData("Status", "blocked", "CK_ubt_Task_Status")]
    [InlineData("Priority", "P5", "CK_ubt_Task_Priority")]
    [InlineData("Size", "XL", "CK_ubt_Task_Size")]
    public async Task Database_RefusesAnEnumerationValueOutsideItsSet(string column, string value, string constraint)
    {
        await using var h = await UbtTestHost.CreateAsync();
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, Ct);

        var ex = await Assert.ThrowsAsync<SqliteException>(() =>
            h.ExecAsync($"UPDATE ubt_Task SET {column} = '{value}'"));

        Assert.Equal(19, ex.SqliteErrorCode); // SQLITE_CONSTRAINT
        Assert.Contains(constraint, ex.Message);
    }

    [Fact]
    public async Task BlockedFlag_ShowsAsBlocked_OnlyForOpenOrInProgress()
    {
        await using var h = await UbtTestHost.CreateAsync();
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "blocker"), ChangeContext.Owner, Ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "blocked"), ChangeContext.Owner, Ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks, ChangeContext.Owner, Ct);

        async Task<(bool, string)> Shown(ItemStatus s)
        {
            var t = await h.Ubt.SetStatusAsync(new TaskRef("DM-2"), s, null, null, ChangeContext.Owner, Ct);
            return (t.IsBlocked, t.DisplayStatus);
        }

        Assert.Equal((true, "blocked"), await Shown(ItemStatus.Open));
        Assert.Equal((true, "blocked"), await Shown(ItemStatus.InProgress));
        Assert.Equal((true, "waiting"), await Shown(ItemStatus.Waiting));
        Assert.Equal((true, "deferred"), await Shown(ItemStatus.Deferred));
        Assert.Equal((true, "watch"), await Shown(ItemStatus.Watch));
    }
}