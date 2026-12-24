namespace AgentsHub.Ubt.Tests;

public class FindTests
{
    [Fact]
    public async Task Find_MatchesTitleDescriptionAndNotes_HostileQueryIsLiteral()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "Guard for unlock close", Description: "named pipe squatting"),
            ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "Other"), ChangeContext.Owner, ct);
        await h.Ubt.AddNoteAsync(new TaskRef("DM-2"), "мітка пошуку", ChangeContext.Owner, ct);
        Assert.Equal(["DM-1"], (await h.Ubt.FindAsync("pipe squatting", "DM", 10, ct)).Select(x => x.DisplayId));
        Assert.Equal(["DM-2"], (await h.Ubt.FindAsync("мітка", null, 10, ct)).Select(x => x.DisplayId));
        Assert.Empty(await h.Ubt.FindAsync("\"unbalanced AND (", null, 10, ct));
    }

    [Fact]
    public async Task FindHit_CarriesTheTasksUpdatedAt()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var created = await h.Ubt.CreateTaskAsync(new NewTask("DM", "Descale the kettle"), ChangeContext.Owner, ct);
        h.Db.Time.Advance(TimeSpan.FromHours(3));
        var updated = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("Descale the kettle monthly"),
            created.Revision, ChangeContext.Owner, ct);
        Assert.NotEqual(created.UpdatedAt, updated.UpdatedAt);
        Assert.Equal(updated.UpdatedAt, Assert.Single(await h.Ubt.FindAsync("kettle", "DM", 10, ct)).UpdatedAt);
    }

    [Fact]
    public async Task FindPage_CountsTasksTheLimitLeftOut_OncePerTask()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        foreach (var title in (string[])["pipe a", "pipe b", "pipe c"])
            await h.Ubt.CreateTaskAsync(new NewTask("DM", title), ChangeContext.Owner, ct);
        await h.Ubt.AddNoteAsync(new TaskRef("DM-1"), "pipe again", ChangeContext.Owner, ct);

        var page = await h.Ubt.FindPageAsync("pipe", "DM", 2, ct);

        Assert.Equal((2, 1), (page.Hits.Count, page.Remaining));
        Assert.Equal(0, (await h.Ubt.FindPageAsync("pipe", "DM", 3, ct)).Remaining);
    }
}