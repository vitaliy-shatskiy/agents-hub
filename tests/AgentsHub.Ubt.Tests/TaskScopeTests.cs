namespace AgentsHub.Ubt.Tests;

public sealed class TaskScopeTests
{
    private static async Task<(UbtTestHost Host, long Personal, long Work)> LinkedAcrossOrgsAsync(FakeTimeProvider time,
        CancellationToken ct)
    {
        var h = await UbtTestHost.CreateAsync(time);
        var personal = (await h.SeedAsync()).OrgId;
        var work = await h.Ubt.CreateOrgAsync("Work", DataClass.Work, ChangeContext.Owner, ct);
        await h.Ubt.CreateProjectAsync(work, "AG", "Agents Hub", ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "personal"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("AG", "secret work", Description: "work detail"), ChangeContext.Owner,
            ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("AG-1"), LinkTypes.Blocks, ChangeContext.Owner, ct);
        return (h, personal, work);
    }

    [Fact]
    public async Task PersonalScope_LinkedWorkTask_DisplayIdOnly()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-10-09T08:00:00Z"));
        var ct = TestContext.Current.CancellationToken;
        var (h, personal, _) = await LinkedAcrossOrgsAsync(time, ct);
        await using var _h = h;

        var links = await h.Ubt.TaskLinksAsync(new TaskRef("DM-1"), 100, [personal], ct);
        var asOf = await h.Ubt.TaskSnapshotAsync(new TaskRef("DM-1"), time.GetUtcNow(), [personal], ct);
        var history = await h.Ubt.TaskHistoryAsync(new TaskRef("DM-1"), null, 100, null, null, ct);

        var link = Assert.Single(links.Links);
        Assert.Equal(("AG-1", (TaskView?)null), (link.OtherDisplayId, link.Other));
        Assert.Equal([new TaskLinkVersion(link.Id, LinkTypes.Blocks, true, "AG-1", null, null)], asOf!.Links);
        Assert.Contains(history.Items, i => i.Text == "blocks AG-1");
        Assert.DoesNotContain(history.Items,
            i => $"{i.Text} {i.Cause} {string.Join(' ', i.Changes)}".Contains("secret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WorkScope_LinkedWorkTask_Full()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-10-09T08:00:00Z"));
        var ct = TestContext.Current.CancellationToken;
        var (h, personal, work) = await LinkedAcrossOrgsAsync(time, ct);
        await using var _h = h;

        var scoped = await h.Ubt.TaskLinksAsync(new TaskRef("DM-1"), 100, [personal, work], ct);
        var all = await h.Ubt.TaskLinksAsync(new TaskRef("DM-1"), 100, null, ct);
        var asOf = await h.Ubt.TaskSnapshotAsync(new TaskRef("DM-1"), time.GetUtcNow(), [work, personal], ct);

        Assert.Equal(("secret work", "work detail"),
            (scoped.Links[0].Other!.Title, scoped.Links[0].Other!.Description));
        Assert.Equal("secret work", all.Links[0].Other!.Title);
        Assert.Equal(("secret work", "blocked"), (asOf!.Links[0].OtherTitle, asOf.Links[0].OtherStatus));
    }

    [Fact]
    public async Task ExplainBlockedMany_BlockerOutsideScope_NoStatus()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var personal = (await h.SeedAsync()).OrgId;
        var work = await h.Ubt.CreateOrgAsync("Work", DataClass.Work, ChangeContext.Owner, ct);
        await h.Ubt.CreateProjectAsync(work, "AG", "Agents Hub", ChangeContext.Owner, ct);
        var cs = await h.Ubt.CreateTaskAsync(new NewTask("DM", "personal"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("AG", "secret work"), ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("AG-1"), new TaskRef("DM-1"), LinkTypes.Blocks, ChangeContext.Owner, ct);

        var scoped = await h.Ubt.ExplainBlockedManyAsync([cs.Id], [personal], ct);
        var both = await h.Ubt.ExplainBlockedManyAsync([cs.Id], [personal, work], ct);

        Assert.Equal(["blocked by AG-1"], scoped[cs.Id]);
        Assert.Equal(["blocked by AG-1 (Open)"], both[cs.Id]);
        Assert.Equal(both[cs.Id], await h.Ubt.ExplainBlockedAsync(new TaskRef("DM-1"), ct));
    }

    [Fact]
    public async Task AsOf_OverLinkCap_ReadinessLinkKept()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-10-09T08:00:00Z"));
        await using var h = await UbtTestHost.CreateAsync(time);
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "hub"), ChangeContext.Owner, ct);
        foreach (var i in Enumerable.Range(2, 101))
        {
            await h.Ubt.CreateTaskAsync(new NewTask("DM", $"r{i}"), ChangeContext.Owner, ct);
            await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef($"DM-{i}"), "related", ChangeContext.Owner, ct);
        }

        await h.Ubt.CreateTaskAsync(new NewTask("DM", "blocked one"), ChangeContext.Owner, ct);
        var blocks = await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-103"), LinkTypes.Blocks,
            ChangeContext.Owner, ct);

        var asOf = (await h.Ubt.TaskSnapshotAsync(new TaskRef("DM-1"), time.GetUtcNow(), null, ct))!;

        Assert.Equal(100, asOf.Links.Count);
        Assert.Equal((blocks, "DM-103"), (asOf.Links[0].Id, asOf.Links[0].OtherDisplayId));
    }

    [Fact]
    public async Task Activity_LinkIntoScopedProject_Listed()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var work = await h.Ubt.CreateOrgAsync("Work", DataClass.Work, ChangeContext.Owner, ct);
        await h.Ubt.CreateProjectAsync(work, "AG", "Agents Hub", ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "c"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("AG", "a"), ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("AG-1"), new TaskRef("DM-1"), "related", ChangeContext.Owner, ct);

        var cs = await h.Ubt.ActivityAsync(["DM"], null, 100, null, null, ct);
        var ah = await h.Ubt.ActivityAsync(["AG"], null, 100, null, null, ct);

        Assert.Equal(("link", "related DM-1", "AG-1"),
            (cs.Items[0].Change.Kind, cs.Items[0].Change.Text, cs.Items[0].TaskDisplayId));
        Assert.Equal("link", ah.Items[0].Change.Kind);
        Assert.DoesNotContain(cs.Items, i => i.Change.Kind == "task" && i.TaskDisplayId == "AG-1");
    }

    [Fact]
    public async Task Waiting_LabelWithoutLogRow_FallsBack()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-10-09T08:00:00Z"));
        await using var h = await UbtTestHost.CreateAsync(time);
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "logged", Labels: ["needs-owner"]), ChangeContext.Owner, ct);
        time.Advance(TimeSpan.FromMinutes(1));
        var bare = await h.Ubt.CreateTaskAsync(new NewTask("DM", "unlogged"), ChangeContext.Owner, ct);
        await h.ExecAsync("""
                          INSERT INTO ubt_TaskLabel (TaskId, LabelId, OrgId, ProjectId, IsRemoved, Revision)
                          SELECT t.Id, l.Id, t.OrgId, t.ProjectId, 0, 1 FROM ubt_Task t, ubt_Label l WHERE t.Number = 2 AND l.Name = 'needs-owner'
                          """);

        var page = await h.Ubt.WaitingAsync(new TaskFilter(["DM"]), null, 50, ct);

        Assert.Equal(["DM-1", "DM-2"], page.Items.Select(i => i.Task.DisplayId));
        Assert.Equal((bare.UpdatedAt, (string?)null), (page.Items[1].Since, page.Items[1].AskedBy.Agent));
    }
}