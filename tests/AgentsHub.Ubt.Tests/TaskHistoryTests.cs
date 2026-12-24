namespace AgentsHub.Ubt.Tests;

public sealed class TaskHistoryTests
{
    private static readonly ChangeContext Agent = new("s1", null, null, "a1", 10);

    private static async Task<(UbtTestHost Host, FakeTimeProvider Time)> HostAsync()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-10-09T08:00:00Z"));
        var h = await UbtTestHost.CreateAsync(time);
        await h.SeedAsync();
        return (h, time);
    }

    private static Task<TaskView> AddAsync(UbtTestHost h, string title, CancellationToken ct, ChangeContext? ctx = null)
    {
        return h.Ubt.CreateTaskAsync(new NewTask("DM", title), ctx ?? ChangeContext.Owner, ct);
    }

    [Fact]
    public async Task History_Paged_NewestFirst()
    {
        var (h, _) = await HostAsync();
        await using var _h = h;
        var ct = TestContext.Current.CancellationToken;
        var t = await AddAsync(h, "v0", ct);
        foreach (var i in Enumerable.Range(1, 24))
            t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch($"v{i}"), t.Revision,
                ChangeContext.Owner, ct);

        var first = await h.Ubt.TaskHistoryAsync(new TaskRef("DM-1"), null, 20, null, null, ct);
        var second = await h.Ubt.TaskHistoryAsync(new TaskRef("DM-1"), first.Items[^1].Seq, 20, null, null, ct);

        Assert.Equal((20, 25, true), (first.Items.Count, first.Total, first.HasMore));
        Assert.Equal((5, 25, false), (second.Items.Count, second.Total, second.HasMore));
        var seqs = first.Items.Concat(second.Items).Select(i => i.Seq).ToList();
        Assert.Equal(seqs.OrderDescending(), seqs);
        Assert.Equal(25, seqs.Distinct().Count());
        Assert.Equal([new FieldDiff("title", "v23", "v24")], first.Items[0].Changes);
        Assert.Equal(("task", "create"), (second.Items[^1].Kind, second.Items[^1].Op));
    }

    [Fact]
    public async Task History_FieldDiff_FromChangedToAfter()
    {
        var (h, _) = await HostAsync();
        await using var _h = h;
        var ct = TestContext.Current.CancellationToken;
        var t = await AddAsync(h, "a", ct);
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("b"), t.Revision, ChangeContext.Owner, ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"),
            new TaskPatch(Priority: Priority.P1, DueAt: DateTimeOffset.Parse("2026-11-01T10:00:00Z")),
            t.Revision, Agent, ct);

        var page = await h.Ubt.TaskHistoryAsync(new TaskRef("DM-1"), null, 20, null, null, ct);
        var priority = await h.Ubt.TaskHistoryAsync(new TaskRef("DM-1"), null, 20, "priority", null, ct);

        var newest = page.Items[0];
        Assert.Equal([new FieldDiff("dueAt", null, "2026-11-01T10:00:00.000Z"), new FieldDiff("priority", "P2", "P1")],
            newest.Changes.OrderBy(c => c.Field, StringComparer.Ordinal));
        Assert.Equal(("a1", "s1", 10L), (newest.By.Agent, newest.By.Session, newest.By.Tokens));
        Assert.Equal([newest.Seq], priority.Items.Select(i => i.Seq));
        Assert.Equal(1, priority.Total);
    }

    [Fact]
    public async Task History_NoteLabelLink_InTimeline()
    {
        var (h, _) = await HostAsync();
        await using var _h = h;
        var ct = TestContext.Current.CancellationToken;
        await AddAsync(h, "a", ct);
        await AddAsync(h, "b", ct);
        await h.Ubt.AddNoteAsync(new TaskRef("DM-1"), "hello", ChangeContext.Owner, ct);
        await h.Ubt.SetLabelAsync(new TaskRef("DM-1"), "needs-owner", true, ChangeContext.Owner, ct);
        var link = await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks,
            ChangeContext.Owner, ct);
        await h.Ubt.SetLabelAsync(new TaskRef("DM-1"), "needs-owner", false, ChangeContext.Owner, ct);
        await h.Ubt.RemoveLinkAsync(link, ChangeContext.Owner, ct);

        var items = (await h.Ubt.TaskHistoryAsync(new TaskRef("DM-1"), null, 20, null, null, ct)).Items;
        var incoming =
            (await h.Ubt.TaskHistoryAsync(new TaskRef("DM-2"), null, 20, null, null, ct)).Items.Where(i =>
                i.Kind == "link");

        Assert.Equal(
            [
                ("link", "- blocks DM-2"), ("label", "-needs-owner"), ("link", "blocks DM-2"),
                ("label", "+needs-owner"), ("note", "hello"), ("task", null)
            ],
            items.Select(i => (i.Kind, i.Text)));
        Assert.Equal(["- DM-1 blocks", "DM-1 blocks"], incoming.Select(i => i.Text));
    }

    [Fact]
    public async Task History_BlockedFlip_IsReadinessEventWithCause()
    {
        var (h, _) = await HostAsync();
        await using var _h = h;
        var ct = TestContext.Current.CancellationToken;
        await AddAsync(h, "a", ct);
        await AddAsync(h, "blocker", ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-2"), new TaskRef("DM-1"), LinkTypes.Blocks, ChangeContext.Owner, ct);
        await h.Ubt.SetStatusAsync(new TaskRef("DM-2"), ItemStatus.Done, null, null, Agent, ct);

        var items = (await h.Ubt.TaskHistoryAsync(new TaskRef("DM-1"), null, 20, null, null, ct)).Items;

        Assert.Equal(
            [
                ("readiness", "unblocked", "DM-2"), ("readiness", "blocked", "DM-2"), ("link", "create", null),
                ("task", "create", null)
            ],
            items.Select(i => (i.Kind, i.Op, i.Cause)));
        Assert.All(items.Where(i => i.Kind == "readiness"), i => Assert.Empty(i.Changes));
        Assert.DoesNotContain(items, i => i is { Kind: "task", Op: "update", Changes.Count: 0 });
        Assert.Equal("a1", items[0].By.Agent);
    }

    [Fact]
    public async Task History_FilterAuthorOwner_OnlyOwnerRows()
    {
        var (h, _) = await HostAsync();
        await using var _h = h;
        var ct = TestContext.Current.CancellationToken;
        var t = await AddAsync(h, "a", ct, Agent);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("b"), t.Revision, ChangeContext.Owner, ct);
        await h.Ubt.AddNoteAsync(new TaskRef("DM-1"), "by agent", Agent, ct);
        await h.Ubt.AddNoteAsync(new TaskRef("DM-1"), "by owner", ChangeContext.Owner, ct);

        var owner = await h.Ubt.TaskHistoryAsync(new TaskRef("DM-1"), null, 20, null, AuthorKind.Owner, ct);
        var agents = await h.Ubt.TaskHistoryAsync(new TaskRef("DM-1"), null, 20, null, AuthorKind.Agent, ct);

        Assert.Equal(2, owner.Total);
        Assert.All(owner.Items, i => Assert.Equal("owner", i.By.Agent));
        Assert.Equal(3, agents.Total);
        Assert.All(agents.Items, i => Assert.Equal("a1", i.By.Agent));
    }

    [Fact]
    public async Task AsOf_BeforeCreation_Null()
    {
        var (h, _) = await HostAsync();
        await using var _h = h;
        var ct = TestContext.Current.CancellationToken;
        var t = await AddAsync(h, "a", ct);

        Assert.Null(await h.Ubt.TaskSnapshotAsync(new TaskRef("DM-1"), t.CreatedAt.AddMilliseconds(-1), null, ct));
        Assert.Equal("a", (await h.Ubt.TaskSnapshotAsync(new TaskRef("DM-1"), t.CreatedAt, null, ct))!.Task.Title);
    }

    [Fact]
    public async Task Snapshot_LabelsAndLinksAsOf()
    {
        var (h, time) = await HostAsync();
        await using var _h = h;
        var ct = TestContext.Current.CancellationToken;
        await AddAsync(h, "a", ct);
        await AddAsync(h, "b", ct);
        await h.Ubt.SetLabelAsync(new TaskRef("DM-1"), "xx", true, ChangeContext.Owner, ct);
        var link = await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks,
            ChangeContext.Owner, ct);
        var t0 = time.GetUtcNow();
        time.Advance(TimeSpan.FromMinutes(1));
        await h.Ubt.SetLabelAsync(new TaskRef("DM-1"), "xx", false, ChangeContext.Owner, ct);
        await h.Ubt.RemoveLinkAsync(link, ChangeContext.Owner, ct);
        var t1 = time.GetUtcNow();

        var before = (await h.Ubt.TaskSnapshotAsync(new TaskRef("DM-1"), t0.AddMilliseconds(1), null, ct))!;
        var after = (await h.Ubt.TaskSnapshotAsync(new TaskRef("DM-1"), t1.AddMilliseconds(1), null, ct))!;

        Assert.Equal(["xx"], before.Task.Labels);
        Assert.Equal([new TaskLinkVersion(link, LinkTypes.Blocks, true, "DM-2", "b", "blocked")], before.Links);
        Assert.Empty(after.Task.Labels);
        Assert.Empty(after.Links);
    }

    [Fact]
    public async Task Snapshot_OtherTaskStatusAsOf()
    {
        var (h, time) = await HostAsync();
        await using var _h = h;
        var ct = TestContext.Current.CancellationToken;
        await AddAsync(h, "a", ct);
        await AddAsync(h, "b", ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), "related", ChangeContext.Owner, ct);
        var t0 = time.GetUtcNow();
        time.Advance(TimeSpan.FromMinutes(1));
        await h.Ubt.SetStatusAsync(new TaskRef("DM-2"), ItemStatus.Done, null, null, ChangeContext.Owner, ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-2"), new TaskPatch("b2"),
            (await h.Ubt.GetTaskAsync(new TaskRef("DM-2"), ct)).Revision, ChangeContext.Owner, ct);

        var then = (await h.Ubt.TaskSnapshotAsync(new TaskRef("DM-1"), t0.AddMilliseconds(1), null, ct))!;
        var now = (await h.Ubt.TaskSnapshotAsync(new TaskRef("DM-1"), time.GetUtcNow(), null, ct))!;

        Assert.Equal(("DM-2", "b", "open"),
            (then.Links[0].OtherDisplayId, then.Links[0].OtherTitle, then.Links[0].OtherStatus));
        Assert.Equal(("b2", "done"), (now.Links[0].OtherTitle, now.Links[0].OtherStatus));
    }

    [Fact]
    public async Task Links_ReadinessFirst_CappedWithTotal()
    {
        var (h, _) = await HostAsync();
        await using var _h = h;
        var ct = TestContext.Current.CancellationToken;
        foreach (var i in Enumerable.Range(1, 5))
            await AddAsync(h, $"t{i}", ct);
        var related = await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), "related", ChangeContext.Owner,
            ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-3"), new TaskRef("DM-1"), "related", ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-4"), "related", ChangeContext.Owner, ct);
        var blocks = await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-5"), LinkTypes.Blocks,
            ChangeContext.Owner, ct);

        var page = await h.Ubt.TaskLinksAsync(new TaskRef("DM-1"), 2, null, ct);
        var all = await h.Ubt.TaskLinksAsync(new TaskRef("DM-1"), 100, null, ct);

        Assert.Equal(4, page.Total);
        Assert.Equal([(blocks, "DM-5", true), (related, "DM-2", true)],
            page.Links.Select(l => (l.Id, l.OtherDisplayId, l.Outgoing)));
        Assert.Contains(all.Links, l => l is { Outgoing: false, Other.DisplayId: "DM-3" });
    }

    [Fact]
    public async Task Notes_Paged_OldestFirst()
    {
        var (h, _) = await HostAsync();
        await using var _h = h;
        var ct = TestContext.Current.CancellationToken;
        await AddAsync(h, "a", ct);
        foreach (var i in Enumerable.Range(1, 60))
            await h.Ubt.AddNoteAsync(new TaskRef("DM-1"), $"n{i}", Agent, ct);

        var first = await h.Ubt.NotesPageAsync(new TaskRef("DM-1"), 0, 50, ct);
        var second = await h.Ubt.NotesPageAsync(new TaskRef("DM-1"), first.Notes[^1].Id, 50, ct);

        Assert.Equal((50, 60, true, "n1", "s1"),
            (first.Notes.Count, first.Total, first.HasMore, first.Notes[0].Text, first.Notes[0].By));
        Assert.Equal((10, false, "n60"), (second.Notes.Count, second.HasMore, second.Notes[^1].Text));
    }
}