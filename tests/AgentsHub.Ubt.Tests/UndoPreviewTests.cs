using static AgentsHub.Ubt.Tests.UndoKit;

namespace AgentsHub.Ubt.Tests;

public sealed class UndoPreviewTests
{
    [Fact]
    public async Task Preview_PriorityChange_OneLine()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a", Priority.P1);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Priority: Priority.P2), t.Revision, Site, Ct);

        var p = await PreviewAsync(h);

        var step = Assert.Single(p.Steps);
        var line = Assert.Single(step.Changes);
        Assert.Equal(("DM-1", "priority P1 -> P2", "P2", "P2", "P1", false),
            (line.TaskDisplayId, line.Text, line.Owner, line.Current, line.Result, line.Conflict));
        Assert.False(p.More);
    }

    [Fact]
    public async Task Preview_AgentAndCliWrites_NotOnTheStack()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a");
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("agent"), t.Revision, Agent, Ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("cli"), t.Revision,
            ChangeContext.Owner with { Session = "cli" }, Ct);

        Assert.Empty((await PreviewAsync(h)).Steps);
    }

    [Fact]
    public async Task Preview_CapAfterUndoneStepsAndWindow()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-10-22T10:00:00Z"));
        await using var h = await UbtTestHost.CreateAsync(time);
        await h.SeedAsync();
        var t = await TaskAsync(h, "a");
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("old"), t.Revision, Site, Ct);
        time.Advance(TimeSpan.FromHours(25));
        t = await GetAsync(h, "DM-1");
        for (var i = 0; i < 60; i++)
            t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch($"t{i}"), t.Revision, Site, Ct);
        await ApplyAsync(h, 5);

        var p = await PreviewAsync(h, 50);

        Assert.Equal(50, p.Steps.Count);
        Assert.Equal("title t53 -> t54", p.Steps[0].Changes.Single().Text);
        Assert.Equal("title t4 -> t5", p.Steps[^1].Changes.Single().Text);
        Assert.False(p.More);
    }

    [Fact]
    public async Task Preview_AgentChangedTheFieldSince_Conflict()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a", Priority.P1);
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Priority: Priority.P2), t.Revision, Site,
            Ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Priority: Priority.P3), t.Revision, Agent, Ct);

        var line = Line(await PreviewAsync(h), "priority");

        Assert.Equal(("P2", "P3", "P1", true, true, "a1"),
            (line.Owner, line.Current, line.Result, line.Conflict, line.Confirmable, line.CurrentBy?.Agent));
    }

    [Fact]
    public async Task Preview_TwoSteps_OlderJudgedAfterTheNewer()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a", Priority.P1);
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Priority: Priority.P2), t.Revision, Site,
            Ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Priority: Priority.P3), t.Revision, Site, Ct);

        var p = await PreviewAsync(h, 2);

        Assert.Equal(2, p.Steps.Count);
        Assert.All(p.Steps, s => Assert.False(s.Changes.Single().Conflict));
        Assert.Equal("P1", Line(p, "priority", 1).Result);
    }

    [Fact]
    public async Task Preview_StatusWithClosedFields_OneLine_NoBookkeeping()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a");
        await h.Ubt.SetStatusAsync(new TaskRef("DM-1"), ItemStatus.Done, t.Revision, "shipped", Site, Ct);

        var step = Assert.Single((await PreviewAsync(h)).Steps);

        var line = Assert.Single(step.Changes);
        Assert.Equal((UndoChangeKind.Status, "status", "done", "open"),
            (line.Kind, line.Field, line.Owner, line.Result));
    }

    [Fact]
    public async Task Preview_ReleaseThenReclaimedByAnother_Conflict()
    {
        await using var h = await HostAsync();
        await TaskAsync(h, "a");
        var t = await h.Ubt.ClaimAsync(new TaskRef("DM-1"), false, Agent, Ct);
        await h.Ubt.ReleaseAtAsync(new TaskRef("DM-1"), t.Revision, Site, Ct);
        Assert.False(Line(await PreviewAsync(h), "status").Conflict);
        await h.Ubt.ClaimAsync(new TaskRef("DM-1"), false, new ChangeContext("s2", null, null, "a2", null), Ct);

        var line = Line(await PreviewAsync(h), "status");

        Assert.Equal(("open", "in_progress", true, true, "a2"),
            (line.Owner, line.Result, line.Conflict, line.Confirmable, line.CurrentBy?.Agent));
    }

    [Fact]
    public async Task Preview_TaskCreateTouchedByAnAgent_Refused()
    {
        await using var h = await HostAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "mine", Labels: ["brand-new"]), Site, Ct);
        var t = await GetAsync(h, "DM-1");
        await h.Ubt.AddNoteAtAsync(new TaskRef("DM-1"), "agent note", t.Revision, Agent, Ct);

        var p = await PreviewAsync(h);

        var create = p.Steps.Single().Changes.Single(c => c.Entity == "task");
        Assert.Equal((UndoChangeKind.Create, true, false), (create.Kind, create.Conflict, create.Confirmable));
        Assert.NotNull(create.Reason);
    }

    [Fact]
    public async Task Preview_StopsBeforeTheStepPastMaxBulkTasks()
    {
        await using var h = await HostAsync();
        var pairs = new List<TaskAt>();
        for (var i = 1; i <= UbtService.MaxBulk; i++)
            pairs.Add(new TaskAt(new TaskRef($"DM-{i}"), (await TaskAsync(h, $"t{i}")).Revision));
        var extra = await TaskAsync(h, "extra");
        await h.Ubt.SetPriorityManyAtAsync(pairs, Priority.P0, Site, Ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef(extra.DisplayId), new TaskPatch("x"), extra.Revision, Site, Ct);

        var p = await PreviewAsync(h, 2);

        Assert.Single(p.Steps);
        Assert.True(p.CapReached);
    }

    [Fact]
    public async Task Preview_Redo_EmptiedByANewSiteWrite_EvenAfterANoopUndo()
    {
        await using var h = await HostAsync();
        var t = await TaskAsync(h, "a", Priority.P1);
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Priority: Priority.P2), t.Revision, Site,
            Ct);
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Priority: Priority.P3), t.Revision, Agent,
            Ct);
        var noop = await ApplyAsync(h);
        Assert.Equal((0, 1), (noop.Reverted, noop.Kept));
        Assert.Single((await PreviewAsync(h, 1, UndoDirection.Redo)).Steps);

        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("new"), t.Revision, Site, Ct);

        Assert.Empty((await PreviewAsync(h, 1, UndoDirection.Redo)).Steps);
        Assert.Equal("title a -> new", (await PreviewAsync(h)).Steps.Single().Changes.Single().Text);
    }
}