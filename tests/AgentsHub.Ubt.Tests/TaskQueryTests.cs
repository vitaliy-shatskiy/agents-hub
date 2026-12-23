namespace AgentsHub.Ubt.Tests;

public sealed class TaskQueryTests
{
    private const string BlockedWord = "blocked";
    private static readonly ChangeContext Agent = new("s1", null, null, "a1", null);
    private static readonly string[] LiveDisplay = ["open", "in_progress", "blocked", "waiting", "deferred", "watch"];

    private static readonly ItemStatus[] LiveStored =
        [ItemStatus.Open, ItemStatus.InProgress, ItemStatus.Waiting, ItemStatus.Deferred, ItemStatus.Watch];

    private static async Task SeedTwoAsync(UbtTestHost h, CancellationToken ct)
    {
        await h.SeedAsync();
        var work = await h.Ubt.CreateOrgAsync("Work", DataClass.Work, ChangeContext.Owner, ct);
        await h.Ubt.CreateProjectAsync(work, "AG", "Agents Hub", ChangeContext.Owner, ct);
    }

    private static Task<TaskView> AddAsync(UbtTestHost h, string title, CancellationToken ct, string project = "DM",
        Priority priority = Priority.P2,
        ItemStatus status = ItemStatus.Open, IReadOnlyList<string>? labels = null, string? description = null,
        ChangeContext? ctx = null)
    {
        return h.Ubt.CreateTaskAsync(new NewTask(project, title, Priority: priority, Status: status, Labels: labels,
                Description: description,
                Acceptance: priority <= Priority.P1 ? "AC1" : null),
            ctx ?? ChangeContext.Owner, ct);
    }

    private static async Task<List<long>> IdsAsync(UbtTestHost h, TaskFilter f, CancellationToken ct)
    {
        return [.. (await h.Ubt.QueryTasksAsync(f, TaskOrder.Number, null, 200, ct)).Tasks.Select(t => t.Id)];
    }

    private static int Compare(TaskOrder order, TaskView a, TaskView b)
    {
        return order switch
        {
            TaskOrder.Number => string.CompareOrdinal(a.ProjectKey, b.ProjectKey) is var k and not 0 ? k
                : TaskKey.Of(a).Number.CompareTo(TaskKey.Of(b).Number) is var n and not 0 ? n : a.Id.CompareTo(b.Id),
            TaskOrder.UpdatedDesc => b.UpdatedAt.CompareTo(a.UpdatedAt) is var u and not 0 ? u : b.Id.CompareTo(a.Id),
            TaskOrder.Priority => a.Priority.CompareTo(b.Priority) is var p and not 0 ? p
                : b.UpdatedAt.CompareTo(a.UpdatedAt) is var u2 and not 0 ? u2 : b.Id.CompareTo(a.Id),
            TaskOrder.Newest => b.CreatedAt.CompareTo(a.CreatedAt) is var c and not 0 ? c : b.Id.CompareTo(a.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(order))
        };
    }

    [Fact]
    public async Task Tasks_KeysetPaging_NoDuplicatesAcrossPages()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-10-09T08:00:00Z"));
        await using var h = await UbtTestHost.CreateAsync(time);
        var ct = TestContext.Current.CancellationToken;
        await SeedTwoAsync(h, ct);
        foreach (var i in Enumerable.Range(1, 120))
        {
            foreach (var key in new[] { "DM", "AG" })
                await AddAsync(h, $"t{i}", ct, key, (Priority)(i % 5));
            // i 40..54 share one instant: 30 rows with equal UpdatedAt and CreatedAt, across both projects with equal numbers
            if (i is < 40 or > 54)
                time.Advance(TimeSpan.FromSeconds(1));
        }

        foreach (var order in Enum.GetValues<TaskOrder>())
        {
            var all = new List<TaskView>();
            TaskKey? after = null;
            var pages = 0;
            while (true)
            {
                var page = await h.Ubt.QueryTasksAsync(new TaskFilter(), order, after, 50, ct);
                pages++;
                Assert.Equal(240, page.Total);
                all.AddRange(page.Tasks);
                if (!page.HasMore)
                    break;
                Assert.Equal(50, page.Tasks.Count);
                after = TaskKey.Of(page.Tasks[^1]);
            }

            Assert.Equal(5, pages);
            Assert.Equal(240, all.Select(t => t.Id).Distinct().Count());
            var sorted = all.ToList();
            sorted.Sort((a, b) => Compare(order, a, b));
            Assert.Equal(sorted.Select(t => t.Id), all.Select(t => t.Id));
        }
    }

    [Fact]
    public async Task Tasks_Total_IsWholeFilterNotRemaining()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        foreach (var i in Enumerable.Range(1, 130))
            await AddAsync(h, $"t{i}", ct);

        var first = await h.Ubt.QueryTasksAsync(new TaskFilter(["DM"]), TaskOrder.Number, null, 100, ct);
        var second = await h.Ubt.QueryTasksAsync(new TaskFilter(["DM"]), TaskOrder.Number, TaskKey.Of(first.Tasks[^1]),
            100, ct);

        Assert.Equal((100, 130, true), (first.Tasks.Count, first.Total, first.HasMore));
        Assert.Equal((30, 130, false), (second.Tasks.Count, second.Total, second.HasMore));
    }

    [Fact]
    public async Task Filter_StatusOpen_ExcludesBlocked()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var a = await AddAsync(h, "a", ct);
        var b = await AddAsync(h, "b", ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-2"), new TaskRef("DM-1"), LinkTypes.Blocks, ChangeContext.Owner, ct);

        Assert.Equal([b.Id], await IdsAsync(h, new TaskFilter(Statuses: ["open"]), ct));
        Assert.Equal([a.Id], await IdsAsync(h, new TaskFilter(Statuses: [BlockedWord]), ct));
        Assert.Equal([a.Id], await IdsAsync(h, new TaskFilter(BlockedOnly: true), ct));
        Assert.Equal([a.Id, b.Id], await IdsAsync(h, new TaskFilter(), ct));
    }

    [Fact]
    public async Task Filter_OrgWork_OnlyWorkProjects()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await SeedTwoAsync(h, ct);
        var personal = await AddAsync(h, "p", ct);
        var work = await AddAsync(h, "w", ct, "AG");

        Assert.Equal([work.Id], await IdsAsync(h, new TaskFilter(Org: DataScope.Work), ct));
        Assert.Equal([personal.Id], await IdsAsync(h, new TaskFilter(Org: DataScope.Personal), ct));
        Assert.Equal(2, (await h.Ubt.CountTasksAsync(new TaskFilter(), ct)).Total);
    }

    [Fact]
    public async Task Filter_LabelsAllOf()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var both = await AddAsync(h, "both", ct, labels: ["by-agent", "xx"]);
        await AddAsync(h, "one", ct, labels: ["by-agent"]);
        await AddAsync(h, "other", ct, labels: ["xx"]);
        await AddAsync(h, "removed", ct, labels: ["by-agent", "xx"]);
        await h.Ubt.SetLabelAsync(new TaskRef("DM-4"), "xx", false, ChangeContext.Owner, ct);

        Assert.Equal([both.Id], await IdsAsync(h, new TaskFilter(Labels: ["by-agent", "xx"]), ct));
    }

    [Fact]
    public async Task Filter_ReadyOnly_EqualsReadySet()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-10-09T08:00:00Z"));
        await using var h = await UbtTestHost.CreateAsync(time);
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await AddAsync(h, "ready", ct);
        await AddAsync(h, "blocked", ct);
        var future = await AddAsync(h, "deferred later", ct);
        var past = await AddAsync(h, "deferred before", ct);
        await AddAsync(h, "asks", ct, labels: ["needs-owner"]);
        await AddAsync(h, "closed", ct, status: ItemStatus.Done);
        await AddAsync(h, "started", ct, status: ItemStatus.InProgress);
        await AddAsync(h, "blocker", ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-8"), new TaskRef("DM-2"), LinkTypes.Blocks, ChangeContext.Owner, ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-3"), new TaskPatch(DeferUntil: time.GetUtcNow().AddDays(1)),
            future.Revision, ChangeContext.Owner, ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-4"), new TaskPatch(DeferUntil: time.GetUtcNow().AddDays(-1)),
            past.Revision, ChangeContext.Owner, ct);

        var ready = (await h.Ubt.ReadyPageAsync("DM", 200, ct)).Tasks.Select(t => t.Id).Order();
        var filtered = (await IdsAsync(h, new TaskFilter(["DM"], ReadyOnly: true), ct)).Order();

        Assert.Equal(ready, filtered);
        Assert.Equal(3, filtered.Count());
    }

    [Fact]
    public async Task Filter_ChangedByOwner_LooksAtLatestRow()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var t = await AddAsync(h, "a", ct, ctx: Agent);
        var other = await AddAsync(h, "b", ct, ctx: Agent);
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("by owner"), t.Revision, ChangeContext.Owner,
            ct);

        Assert.Equal([t.Id], await IdsAsync(h, new TaskFilter(ChangedBy: AuthorKind.Owner), ct));
        Assert.Equal([other.Id], await IdsAsync(h, new TaskFilter(ChangedBy: AuthorKind.Agent), ct));
        Assert.Equal([other.Id], await IdsAsync(h, new TaskFilter(ChangedBySession: "s1"), ct));

        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("by agent"), t.Revision, Agent, ct);

        Assert.Empty(await IdsAsync(h, new TaskFilter(ChangedBy: AuthorKind.Owner), ct));
        Assert.Equal([t.Id, other.Id], await IdsAsync(h, new TaskFilter(ChangedBy: AuthorKind.Agent), ct));
    }

    [Fact]
    public async Task Filter_Text_TitleOrDescription_Literal()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var title = await AddAsync(h, "rate 50%_x now", ct);
        var description = await AddAsync(h, "other", ct, description: "THE 50%_X CASE");
        await AddAsync(h, "rate 50 abx", ct);
        await AddAsync(h, "rate 5000_x", ct);

        Assert.Equal([title.Id, description.Id], await IdsAsync(h, new TaskFilter(Text: "50%_x"), ct));
    }

    [Fact]
    public async Task Filter_Text_TaskId_ExactIdOnly()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await SeedTwoAsync(h, ct);
        var first = await AddAsync(h, "first", ct);
        var second = await AddAsync(h, "second", ct);
        var key = TaskKey.Of(second).Number;
        var mentions = await AddAsync(h, $"follow-up of DM-{key} and {key}", ct);
        var other = await AddAsync(h, "other project", ct, "AG");
        var otherKey = TaskKey.Of(other).Number;
        Assert.NotEqual(key, otherKey);

        Assert.Equal([second.Id], await IdsAsync(h, new TaskFilter(Text: $"DM-{key}"), ct));
        Assert.Equal([second.Id], await IdsAsync(h, new TaskFilter(Text: $" dm-{key} "), ct));
        Assert.Equal(1, otherKey);
        Assert.Equal([other.Id, first.Id], await IdsAsync(h, new TaskFilter(Text: $"{otherKey}"), ct));
        Assert.Equal([second.Id], await IdsAsync(h, new TaskFilter(["DM"], Text: $"{key}"), ct));
        Assert.Equal([mentions.Id], await IdsAsync(h, new TaskFilter(Text: $"DM-{key} and"), ct));
        Assert.Empty(await IdsAsync(h, new TaskFilter(Text: "DM-999"), ct));
        Assert.Equal([first.Id], await IdsAsync(h, new TaskFilter(Text: "first"), ct));
    }

    [Fact]
    public async Task Filter_Text_TaskId_WinsOverStatusFilter()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var done = await AddAsync(h, "shipped", ct, status: ItemStatus.Done);
        var key = TaskKey.Of(done).Number;
        await AddAsync(h, $"follow-up of DM-{key}", ct);
        var open = new TaskFilter(Statuses: ["open"], Text: $"DM-{key}");

        Assert.Equal([done.Id], await IdsAsync(h, open, ct));
        Assert.Equal([done.Id], await IdsAsync(h, open with { ReadyOnly = true }, ct));
        var counts = await h.Ubt.CountTasksAsync(open, ct);
        Assert.Equal(1, counts.Total);
        Assert.Equal(1, counts.ByBoardColumn["done"]);
        Assert.Empty(await IdsAsync(h, open with { ProjectKeys = ["AG"] }, ct));
    }

    [Fact]
    public async Task Counts_ByStatus_SumIsTotal()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await AddAsync(h, "open", ct);
        await AddAsync(h, "blocked", ct);
        await AddAsync(h, "started", ct, status: ItemStatus.InProgress);
        await AddAsync(h, "waiting", ct, status: ItemStatus.Waiting);
        await AddAsync(h, "done", ct, status: ItemStatus.Done);
        await AddAsync(h, "dropped", ct, status: ItemStatus.Dropped);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-3"), new TaskRef("DM-2"), LinkTypes.Blocks, ChangeContext.Owner, ct);

        var counts = await h.Ubt.CountTasksAsync(new TaskFilter(["DM"]), ct);

        Assert.Equal(6, counts.Total);
        Assert.Equal(counts.Total, counts.ByStatus.Values.Sum());
        Assert.Equal(counts.Total, counts.ByBoardColumn.Values.Sum());
        Assert.Equal((1, 1, 1, 1, 1, 1), (counts.ByStatus["open"], counts.ByStatus[BlockedWord],
            counts.ByStatus["in_progress"],
            counts.ByStatus["waiting"], counts.ByStatus["done"], counts.ByStatus["dropped"]));
        Assert.Equal(counts.Total,
            (await h.Ubt.QueryTasksAsync(new TaskFilter(["DM"]), TaskOrder.Number, null, 200, ct)).Total);
    }

    [Fact]
    public async Task Counts_BoardColumns_StartedBlockedUnderInProgress()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await AddAsync(h, "a", ct);
        await AddAsync(h, "b", ct);
        await AddAsync(h, "blocker", ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-3"), new TaskRef("DM-1"), LinkTypes.Blocks, ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-3"), new TaskRef("DM-2"), LinkTypes.Blocks, ChangeContext.Owner, ct);
        var a = await h.Ubt.GetTaskAsync(new TaskRef("DM-1"), ct);
        await h.Ubt.SetStatusAsync(new TaskRef("DM-1"), ItemStatus.InProgress, a.Revision, null, ChangeContext.Owner,
            ct);
        Assert.True((await h.Ubt.GetTaskAsync(new TaskRef("DM-1"), ct)).IsBlocked);

        var counts = await h.Ubt.CountTasksAsync(new TaskFilter(), ct);

        Assert.Equal((1, 1, 1),
            (counts.ByBoardColumn["in_progress"], counts.ByBoardColumn[BlockedWord], counts.ByBoardColumn["open"]));
        Assert.Equal((2, 0, 1),
            (counts.ByStatus[BlockedWord], counts.ByStatus["in_progress"], counts.ByStatus["open"]));
    }

    [Fact]
    public async Task Tasks_FilterCount_MatchesCliCount()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await AddAsync(h, "open", ct);
        await AddAsync(h, "asks", ct, labels: ["needs-owner"]);
        await AddAsync(h, "asks waiting", ct, status: ItemStatus.Waiting, labels: ["needs-owner"]);
        await AddAsync(h, "asked done", ct, status: ItemStatus.Done, labels: ["needs-owner"]);
        await AddAsync(h, "waiting", ct, status: ItemStatus.Waiting);
        await AddAsync(h, "blocked asks", ct, labels: ["needs-owner"]);
        await AddAsync(h, "dropped", ct, status: ItemStatus.Dropped);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-6"), LinkTypes.Blocks, ChangeContext.Owner, ct);

        (TaskFilter Site, TaskQuery Cli, int Expected)[] cases =
        [
            (new TaskFilter(["DM"]), new TaskQuery("DM", null, null, 1), 7),
            (new TaskFilter(["DM"], Statuses: ["waiting"]), new TaskQuery("DM", [ItemStatus.Waiting], null, 1), 2),
            (new TaskFilter(["DM"], Statuses: LiveDisplay, Labels: ["needs-owner"]),
                new TaskQuery("DM", LiveStored, "needs-owner", 1), 3)
        ];
        foreach (var (site, cli, expected) in cases)
        {
            var page = await h.Ubt.ListPageAsync(cli, ct);
            var counts = await h.Ubt.CountTasksAsync(site, ct);
            Assert.Equal(expected, page.Tasks.Count + page.Remaining);
            Assert.Equal(expected, counts.Total);
            Assert.Equal(expected, (await h.Ubt.QueryTasksAsync(site, TaskOrder.UpdatedDesc, null, 1, ct)).Total);
        }
    }

    [Fact]
    public async Task Query_Limit_OutsideRange_Refused()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();

        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.QueryTasksAsync(new TaskFilter(), TaskOrder.Number, null, 0, ct));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.QueryTasksAsync(new TaskFilter(), TaskOrder.Number, null, 201, ct));
        await Assert.ThrowsAsync<RefusedException>(() => h.Ubt.CountTasksAsync(new TaskFilter(Statuses: ["nope"]), ct));
    }

    [Fact]
    public async Task GetTasks_KeepsOrder_SkipsUnknown()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var t1 = await AddAsync(h, "1", ct);
        await AddAsync(h, "2", ct);
        var t3 = await AddAsync(h, "3", ct);

        var views = await h.Ubt.GetTasksAsync([t3.Id, 999, t1.Id], ct);

        Assert.Equal(["DM-3", "DM-1"], views.Select(v => v.DisplayId));
    }

    [Fact]
    public async Task ExplainBlockedMany_EqualsOneByOne()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var tasks = new List<TaskView>();
        foreach (var i in Enumerable.Range(1, 5))
            tasks.Add(await AddAsync(h, $"t{i}", ct));
        await h.Ubt.AddLinkAsync(new TaskRef("DM-3"), new TaskRef("DM-1"), LinkTypes.Blocks, ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-3"), new TaskRef("DM-2"), LinkTypes.Blocks, ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-4"), new TaskRef("DM-2"), LinkTypes.Blocks, ChangeContext.Owner, ct);

        var many = await h.Ubt.ExplainBlockedManyAsync([.. tasks.Select(t => t.Id)], null, ct);

        foreach (var t in tasks)
            Assert.Equal(await h.Ubt.ExplainBlockedAsync(new TaskRef(t.DisplayId), ct), many[t.Id]);
        Assert.Equal((1, 2, 0, 0, 0), (many[tasks[0].Id].Count, many[tasks[1].Id].Count, many[tasks[2].Id].Count,
            many[tasks[3].Id].Count,
            many[tasks[4].Id].Count));
    }
}