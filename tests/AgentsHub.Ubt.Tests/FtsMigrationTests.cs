namespace AgentsHub.Ubt.Tests;

public class FtsMigrationTests
{
    [Fact]
    public async Task MissingFtsTrigger_IsRecreatedAtStart()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.ExecAsync("DROP TRIGGER ubt_task_fts_ai");
        Assert.Contains("ubt_task_fts_ai", await h.FtsMissingAsync());
        await h.RestartAsync();
        Assert.Empty(await h.FtsMissingAsync());
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "after restart"), ChangeContext.Owner, ct);
        Assert.Single(await h.Ubt.FindAsync("restart", "DM", 10, ct));
    }

    [Fact]
    public async Task FtsMatchesRows_AfterRebuildingMigration()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "before rebuild"), ChangeContext.Owner, ct);
        // what EF does for a column type change: an ef_temp_ copy with the same DDL, drop, rename - the triggers vanish
        await h.RebuildTableLikeEfAsync(
            "ubt_Task");
        await h.InsertTaskRowRawAsync(99, "written while triggers were gone");
        await h.RestartAsync();
        Assert.Empty(await h.FtsMissingAsync());
        Assert.Single(await h.Ubt.FindAsync("rebuild", "DM", 10, ct));
        Assert.Single(await h.Ubt.FindAsync("triggers gone", "DM", 10, ct));
    }

    [Fact]
    public async Task Start_Fails_WhenDerivedObjectsStayMissing()
    {
        var ensureNothing = new DerivedSpec((_, _) => Task.CompletedTask, UbtTestHost.Fts.MissingAsync);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TempHubDb.CreateAsync([UbtTestHost.UbtContext], derived: ensureNothing));
        Assert.StartsWith("derived objects missing: ubt_TaskFts, ubt_task_fts_ai", ex.Message);
    }
}