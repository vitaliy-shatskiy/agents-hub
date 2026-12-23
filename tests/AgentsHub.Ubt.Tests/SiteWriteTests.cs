namespace AgentsHub.Ubt.Tests;

public sealed class SiteWriteTests
{
    private static readonly ChangeContext Agent = new("s1", null, null, "a1", null);
    private static readonly ChangeContext Site = new("site:abcd", null, null, "owner", null);

    private static readonly ItemStatus[] LiveStored =
        [ItemStatus.Open, ItemStatus.InProgress, ItemStatus.Waiting, ItemStatus.Deferred, ItemStatus.Watch];

    private static async Task<UbtTestHost> HostAsync(FakeTimeProvider? time = null)
    {
        var h = await UbtTestHost.CreateAsync(time);
        await h.SeedAsync();
        return h;
    }

    private static Task<TaskView> AddAsync(UbtTestHost h, string title, CancellationToken ct,
        ItemStatus status = ItemStatus.Open, IReadOnlyList<string>? labels = null,
        string? description = null, Priority priority = Priority.P2)
    {
        return h.Ubt.CreateTaskAsync(new NewTask("DM", title, Priority: priority, Status: status, Labels: labels,
            Description: description,
            Acceptance: priority <= Priority.P1 ? "AC1" : null), ChangeContext.Owner, ct);
    }

    private static (long, long, Priority, ItemStatus, string) Shape(TaskView t)
    {
        return (t.Id, t.Revision, t.Priority, t.Status, string.Join(',', t.Labels));
    }

    private static async Task<int> LogCountAsync(UbtTestHost h)
    {
        return (await h.LogAsync()).Count;
    }

    [Fact]
    public async Task Update_ClearAndSet_OneRevision()
    {
        await using var h = await HostAsync();
        var ct = TestContext.Current.CancellationToken;
        var t = await AddAsync(h, "a", ct);
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Hours: 2m, Description: "d"), t.Revision,
            ChangeContext.Owner, ct);
        var before = await LogCountAsync(h);

        var after = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"),
            new TaskPatch("x", Clear: [TaskField.Hours, TaskField.Description]), t.Revision, Site, ct);

        Assert.Equal(((decimal?)null, (string?)null, "x", t.Revision + 1),
            (after.Hours, after.Description, after.Title, after.Revision));
        var rows = (await h.LogAsync()).Skip(before).ToList();
        Assert.Equal("task", Assert.Single(rows).Entity);
    }

    [Fact]
    public async Task Update_SetAndClearSameField_Refused()
    {
        await using var h = await HostAsync();
        var ct = TestContext.Current.CancellationToken;
        var t = await AddAsync(h, "a", ct);

        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Hours: 1m, Clear: [TaskField.Hours]), t.Revision,
                Site, ct));
    }

    [Fact]
    public async Task Update_StaleRevision_Conflict_NothingWritten()
    {
        await using var h = await HostAsync();
        var ct = TestContext.Current.CancellationToken;
        var t = await AddAsync(h, "a", ct);
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("agent"), t.Revision, Agent, ct);
        var before = await LogCountAsync(h);

        var ex = await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("mine", Clear: [TaskField.Description]),
                t.Revision - 1, Site, ct));

        Assert.Equal(t.Revision, ex.CurrentRevision);
        Assert.Equal(before, await LogCountAsync(h));
        Assert.Equal("agent", (await h.Ubt.GetTaskAsync(new TaskRef("DM-1"), ct)).Title);
    }

    [Fact]
    public async Task Defer_SetsDateAndStatus_OneRow()
    {
        await using var h = await HostAsync();
        var ct = TestContext.Current.CancellationToken;
        var t = await AddAsync(h, "a", ct);
        var until = DateTimeOffset.Parse("2026-12-01T00:00:00Z");
        var before = await LogCountAsync(h);

        var after = await h.Ubt.DeferAsync(new TaskRef("DM-1"), until, t.Revision, Site, ct);

        Assert.Equal((ItemStatus.Deferred, until, t.Revision + 1),
            (after.Status, after.DeferUntil!.Value, after.Revision));
        Assert.Single((await h.LogAsync()).Skip(before));
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            h.Ubt.DeferAsync(new TaskRef("DM-1"), until, t.Revision, Site, ct));
    }

    [Fact]
    public async Task CloseAsDuplicate_OneTransaction()
    {
        await using var h = await HostAsync();
        var ct = TestContext.Current.CancellationToken;
        await AddAsync(h, "original", ct);
        var dup = await AddAsync(h, "duplicate", ct);
        var before = await LogCountAsync(h);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Ubt.CloseAsDuplicateAsync(new TaskRef("DM-2"), new TaskRef("DM-9"), dup.Revision, Site, ct));
        Assert.Equal(before, await LogCountAsync(h));

        var closed =
            await h.Ubt.CloseAsDuplicateAsync(new TaskRef("DM-2"), new TaskRef("DM-1"), dup.Revision, Site, ct);

        Assert.Equal((ItemStatus.Dropped, "duplicate of DM-1"), (closed.Status, closed.ClosedReason));
        Assert.Equal([new LinkView(1, "DM-2", "DM-1", "duplicates")],
            (await h.Ubt.LinksAsync(new TaskRef("DM-2"), ct)).Select(l => l with { Id = 1 }));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.CloseAsDuplicateAsync(new TaskRef("DM-2"), new TaskRef("DM-1"), closed.Revision, Site, ct));
    }

    [Fact]
    public async Task CloseAsDuplicate_Self_Refused()
    {
        await using var h = await HostAsync();
        var ct = TestContext.Current.CancellationToken;
        var t = await AddAsync(h, "a", ct);

        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.CloseAsDuplicateAsync(new TaskRef("DM-1"), new TaskRef("DM-1"), t.Revision, Site, ct));
    }

    [Fact]
    public async Task Answer_UnblocksDependents()
    {
        await using var h = await HostAsync();
        var ct = TestContext.Current.CancellationToken;
        await AddAsync(h, "question", ct, ItemStatus.Waiting, ["needs-owner"]);
        await AddAsync(h, "dependent", ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks, ChangeContext.Owner, ct);
        Assert.True((await h.Ubt.GetTaskAsync(new TaskRef("DM-2"), ct)).IsBlocked);
        var w = await h.Ubt.GetTaskAsync(new TaskRef("DM-1"), ct);

        var answered = await h.Ubt.AnswerAsync(new TaskRef("DM-1"), "go", AnswerOutcome.Done, w.Revision, Site, ct);

        Assert.Equal((ItemStatus.Done, false), (answered.Status, answered.Labels.Contains("needs-owner")));
        Assert.Equal(["go"], (await h.Ubt.NotesAsync(new TaskRef("DM-1"), ct)).Select(n => n.Text));
        Assert.False((await h.Ubt.GetTaskAsync(new TaskRef("DM-2"), ct)).IsBlocked);
    }

    [Fact]
    public async Task Answer_WithoutLabel_Refused()
    {
        await using var h = await HostAsync();
        var ct = TestContext.Current.CancellationToken;
        var t = await AddAsync(h, "a", ct);
        var before = await LogCountAsync(h);

        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.AnswerAsync(new TaskRef("DM-1"), "go", AnswerOutcome.Open, t.Revision, Site, ct));
        Assert.Equal(before, await LogCountAsync(h));
    }

    [Fact]
    public async Task SingleWrites_StaleRevision_Conflict()
    {
        await using var h = await HostAsync();
        var ct = TestContext.Current.CancellationToken;
        var t = await AddAsync(h, "a", ct, labels: ["xx"]);
        await AddAsync(h, "b", ct);
        var link = await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), "related", ChangeContext.Owner,
            ct);
        await h.Ubt.ClaimAsync(new TaskRef("DM-1"), false, Agent, ct);
        t = await h.Ubt.GetTaskAsync(new TaskRef("DM-1"), ct);
        var stale = t.Revision - 1;
        var before = await LogCountAsync(h);

        Func<Task>[] writes =
        [
            () => h.Ubt.SetLabelAtAsync(new TaskRef("DM-1"), "yy", true, stale, Site, ct),
            () => h.Ubt.AddNoteAtAsync(new TaskRef("DM-1"), "n", stale, Site, ct),
            () => h.Ubt.AddLinkAtAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), "blocks", true, stale, Site, ct),
            () => h.Ubt.RemoveLinkAtAsync(new TaskRef("DM-1"), link, stale, Site, ct),
            () => h.Ubt.ReleaseAtAsync(new TaskRef("DM-1"), stale, Site, ct)
        ];
        foreach (var write in writes)
            Assert.Equal(t.Revision, (await Assert.ThrowsAsync<ConcurrencyConflictException>(write)).CurrentRevision);
        Assert.Equal(before, await LogCountAsync(h));

        Assert.Equal(t.Revision,
            (await h.Ubt.SetLabelAtAsync(new TaskRef("DM-1"), "yy", true, t.Revision, Site, ct)).Revision);
        Assert.Equal(t.Revision, (await h.Ubt.AddNoteAtAsync(new TaskRef("DM-1"), "n", t.Revision, Site, ct)).Revision);
        Assert.Equal(t.Revision,
            (await h.Ubt.RemoveLinkAtAsync(new TaskRef("DM-1"), link, t.Revision, Site, ct)).Revision);
        var released = await h.Ubt.ReleaseAtAsync(new TaskRef("DM-1"), t.Revision, Site, ct);
        Assert.Equal((ItemStatus.Open, (string?)null), (released.Status, released.ClaimedBy));
    }

    [Fact]
    public async Task AddLinkAt_Incoming_ChecksTheCardsTask()
    {
        await using var h = await HostAsync();
        var ct = TestContext.Current.CancellationToken;
        var other = await AddAsync(h, "other", ct);
        var card = await AddAsync(h, "card", ct);
        other = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("other 2"), other.Revision,
            ChangeContext.Owner, ct);
        Assert.NotEqual(other.Revision, card.Revision);
        var before = await LogCountAsync(h);

        var stale = await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            h.Ubt.AddLinkAtAsync(new TaskRef("DM-2"), new TaskRef("DM-1"), "blocks", false, card.Revision - 1, Site,
                ct));
        Assert.Equal(card.Revision, stale.CurrentRevision);
        Assert.Equal(before, await LogCountAsync(h));

        var linked = await h.Ubt.AddLinkAtAsync(new TaskRef("DM-2"), new TaskRef("DM-1"), "blocks", false,
            card.Revision, Site, ct);
        Assert.Equal("DM-2", linked.DisplayId);
        Assert.True(linked.IsBlocked);
        Assert.Equal(
            new LinkView(Assert.Single(await h.Ubt.LinksAsync(new TaskRef("DM-2"), ct)).Id, "DM-1", "DM-2", "blocks"),
            Assert.Single(await h.Ubt.LinksAsync(new TaskRef("DM-2"), ct)));
    }

    [Fact]
    public async Task Bulk_OneStalePair_ConflictNamesIt_NothingWritten()
    {
        await using var h = await HostAsync();
        var ct = TestContext.Current.CancellationToken;
        var seen = new List<TaskView>();
        foreach (var i in Enumerable.Range(1, 12))
            seen.Add(await AddAsync(h, $"t{i}", ct));
        var raised = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-7"), new TaskPatch(Priority: Priority.P0),
            seen[6].Revision, Agent, ct);
        var pairs = seen.Select(t => new TaskAt(new TaskRef(t.DisplayId), t.Revision)).ToList();
        var before = await LogCountAsync(h);

        Func<Task>[] writes =
        [
            () => h.Ubt.SetPriorityManyAtAsync(pairs, Priority.P3, Site, ct),
            () => h.Ubt.SetStatusManyAtAsync(pairs, ItemStatus.Done, "bulk", Site, ct),
            () => h.Ubt.SetLabelManyAtAsync(pairs, "yy", true, Site, ct)
        ];
        foreach (var write in writes)
        {
            var ex = await Assert.ThrowsAsync<StaleTasksException>(write);
            Assert.Equal([new StaleTask(raised.Id, "DM-7", raised.Revision)], ex.Stale);
        }

        Assert.Equal(before, await LogCountAsync(h));
        var now = await h.Ubt.GetTasksAsync([.. seen.Select(t => t.Id)], ct);
        Assert.Equal(seen.Select(t => t.Id == raised.Id ? raised : t).Select(Shape), now.Select(Shape));

        var fresh = now.Select(t => new TaskAt(new TaskRef(t.DisplayId), t.Revision)).ToList();
        var done = await h.Ubt.SetPriorityManyAtAsync(fresh, Priority.P3, Site, ct);
        Assert.All(done, t => Assert.Equal(Priority.P3, t.Priority));
    }

    [Fact]
    public async Task Bulk_UnknownRef_ChangesNone()
    {
        await using var h = await HostAsync();
        var ct = TestContext.Current.CancellationToken;
        var t = await AddAsync(h, "a", ct);
        var before = await LogCountAsync(h);
        TaskAt[] pairs = [new(new TaskRef("DM-1"), t.Revision), new(new TaskRef("DM-99"), 1)];

        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Ubt.SetStatusManyAtAsync(pairs, ItemStatus.Done, null, Site, ct));
        await Assert.ThrowsAsync<NotFoundException>(() => h.Ubt.SetPriorityManyAtAsync(pairs, Priority.P0, Site, ct));
        await Assert.ThrowsAsync<NotFoundException>(() => h.Ubt.SetLabelManyAtAsync(pairs, "yy", true, Site, ct));

        Assert.Equal(before, await LogCountAsync(h));
    }

    [Fact]
    public async Task Bulk_OverMaxBulk_Refused()
    {
        await using var h = await HostAsync();
        var ct = TestContext.Current.CancellationToken;
        var t = await AddAsync(h, "a", ct);
        var before = await LogCountAsync(h);
        var pairs = Enumerable.Repeat(new TaskAt(new TaskRef("DM-1"), t.Revision), UbtService.MaxBulk + 1).ToList();

        Assert.Contains("at most 100",
            (await Assert.ThrowsAsync<RefusedException>(() =>
                h.Ubt.SetStatusManyAtAsync(pairs, ItemStatus.Done, null, Site, ct))).Message);
        await Assert.ThrowsAsync<RefusedException>(() => h.Ubt.SetPriorityManyAtAsync(pairs, Priority.P0, Site, ct));
        await Assert.ThrowsAsync<RefusedException>(() => h.Ubt.SetLabelManyAtAsync(pairs, "yy", true, Site, ct));
        await Assert.ThrowsAsync<RefusedException>(() => h.Ubt.SetLabelManyAtAsync([], "yy", true, Site, ct));

        Assert.Equal(before, await LogCountAsync(h));
    }

    [Fact]
    public async Task Waiting_SetOrderQuestionAndContext()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-10-09T08:00:00Z"));
        await using var h = await HostAsync(time);
        var ct = TestContext.Current.CancellationToken;
        await AddAsync(h, "open asks", ct, labels: ["needs-owner"], description: "Which one?\r\n\r\nMore detail.");
        time.Advance(TimeSpan.FromMinutes(1));
        await AddAsync(h, "waiting asks", ct, ItemStatus.Waiting, ["needs-owner"], priority: Priority.P0);
        await AddAsync(h, "done asked", ct, ItemStatus.Done, ["needs-owner"]);
        time.Advance(TimeSpan.FromMinutes(1));
        await AddAsync(h, "later", ct);
        await h.Ubt.SetLabelAsync(new TaskRef("DM-4"), "needs-owner", true, Agent, ct);
        await h.Ubt.AddNoteAsync(new TaskRef("DM-1"), "context", Agent, ct);
        await h.Ubt.AddNoteAsync(new TaskRef("DM-2"), "first", Agent, ct);
        await h.Ubt.AddNoteAsync(new TaskRef("DM-2"), "the question", Agent, ct);

        var page = await h.Ubt.WaitingAsync(new TaskFilter(["DM"]), null, 50, ct);
        var second = await h.Ubt.WaitingAsync(new TaskFilter(["DM"]),
            new WaitingKey(page.Items[0].Task.Priority, page.Items[0].Since, page.Items[0].Task.Id), 1, ct);

        Assert.Equal(["DM-2", "DM-1", "DM-4"], page.Items.Select(i => i.Task.DisplayId));
        Assert.Equal(3, page.Total);
        Assert.Equal(("the question", (string?)null), (page.Items[0].Question, page.Items[0].ContextNote));
        Assert.Equal(("Which one?", "context"), (page.Items[1].Question, page.Items[1].ContextNote));
        Assert.Equal(("a1", time.GetUtcNow()), (page.Items[2].AskedBy.Agent, page.Items[2].Since));
        Assert.Equal(["DM-1"], second.Items.Select(i => i.Task.DisplayId));
        Assert.True(second.HasMore);
    }

    [Fact]
    public async Task Waiting_Count_MatchesDecisionList()
    {
        await using var h = await HostAsync();
        var ct = TestContext.Current.CancellationToken;
        await AddAsync(h, "a", ct, labels: ["needs-owner"]);
        await AddAsync(h, "b", ct, ItemStatus.Waiting, ["needs-owner"]);
        await AddAsync(h, "c", ct, ItemStatus.Dropped, ["needs-owner"]);
        await AddAsync(h, "d", ct, ItemStatus.Deferred, ["needs-owner"]);
        await AddAsync(h, "e", ct);

        var waiting = await h.Ubt.WaitingAsync(new TaskFilter(["DM"]), null, 50, ct);
        var list = await h.Ubt.ListPageAsync(new TaskQuery("DM", LiveStored, "needs-owner", 1), ct);

        Assert.Equal(3, waiting.Total);
        Assert.Equal(waiting.Total, list.Tasks.Count + list.Remaining);
    }

    [Fact]
    public async Task ColourSlots_IdOrder_NinthIsEight_Idempotent()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var org = await h.Ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, ct);
        foreach (var i in Enumerable.Range(1, 11))
            await h.Ubt.CreateProjectAsync(org, $"P{i:D2}", $"p{i}", i == 3 ? Agent : ChangeContext.Owner, ct);
        await h.ExecAsync("UPDATE ubt_Project SET Colour = NULL");
        var before = await LogCountAsync(h);

        var given = await h.Ubt.EnsureColourSlotsAsync(ChangeContext.Hub, ct);
        var again = await h.Ubt.EnsureColourSlotsAsync(ChangeContext.Hub, ct);

        var projects = (await h.Ubt.ProjectsAsync(ct)).OrderBy(p => p.Id).ToList();
        Assert.Equal((10, 0), (given, again));
        Assert.Equal([1, 2, null, 3, 4, 5, 6, 7, 8, 8, 8], projects.Select(p => p.ColourSlot));
        var rows = (await h.LogAsync()).Skip(before).ToList();
        Assert.Equal(10, rows.Count);
        Assert.All(rows, r => Assert.Equal(("project", "hub"), (r.Entity, r.Agent)));
    }

    [Fact]
    public async Task ColourSlot_AtConfirmedCreation()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var cs = await h.SeedAsync();
        var agentMade = await h.Ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, "BOT", "by agent"),
            Agent, ct);
        var owner = await h.Ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, "AG", "Agents Hub"),
            ChangeContext.Owner, ct);

        Assert.Equal((1, null, 2), (cs.ColourSlot, agentMade.ColourSlot, owner.ColourSlot));
        Assert.Equal(0, await h.Ubt.EnsureColourSlotsAsync(ChangeContext.Hub, ct));
    }

    [Fact]
    public async Task Provenance_IsOwnerAndSiteSession()
    {
        await using var h = await HostAsync();
        var ct = TestContext.Current.CancellationToken;
        var t = await AddAsync(h, "a", ct);
        var before = await LogCountAsync(h);

        t = await h.Ubt.SetPriorityManyAtAsync([new TaskAt(new TaskRef("DM-1"), t.Revision)], Priority.P1, Site, ct) is
            [var one]
            ? one
            : throw new InvalidOperationException();
        await h.Ubt.AddNoteAtAsync(new TaskRef("DM-1"), "n", t.Revision, Site, ct);
        await h.Ubt.SetLabelAtAsync(new TaskRef("DM-1"), "yy", true, t.Revision, Site, ct);

        var rows = (await h.LogAsync()).Skip(before).ToList();
        Assert.True(rows.Count >= 3);
        Assert.All(rows, r => Assert.Equal(("owner", "site:abcd"), (r.Agent, r.Session)));
    }
}