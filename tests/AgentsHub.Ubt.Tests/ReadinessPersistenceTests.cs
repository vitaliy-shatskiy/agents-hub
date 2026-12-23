namespace AgentsHub.Ubt.Tests;

public class ReadinessPersistenceTests
{
    [Fact]
    public async Task AddingBlocksLink_BlocksTarget_InSameTransaction_AndReadyListExcludesIt()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "b"), ChangeContext.Owner, ct);

        await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks, ChangeContext.Owner, ct);

        Assert.Equal("blocked", (await h.Ubt.GetTaskAsync(new TaskRef("DM-2"), ct)).DisplayStatus);
        Assert.Equal(["DM-1"], (await h.Ubt.ReadyAsync("DM", 50, ct)).Select(t => t.DisplayId));
        Assert.Equal(["blocked by DM-1 (Open)"], await h.Ubt.ExplainBlockedAsync(new TaskRef("DM-2"), ct));

        var aNow = await h.Ubt.GetTaskAsync(new TaskRef("DM-1"), ct);
        await h.Ubt.SetStatusAsync(new TaskRef("DM-1"), ItemStatus.Done, aNow.Revision, null, ChangeContext.Owner, ct);
        Assert.False((await h.Ubt.GetTaskAsync(new TaskRef("DM-2"), ct)).IsBlocked);
    }

    [Fact]
    public async Task RemovingBlocksLink_Unblocks()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "b"), ChangeContext.Owner, ct);
        var link = await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks,
            ChangeContext.Owner, ct);

        await h.Ubt.RemoveLinkAsync(link, ChangeContext.Owner, ct);

        Assert.False((await h.Ubt.GetTaskAsync(new TaskRef("DM-2"), ct)).IsBlocked);
    }

    [Fact]
    public async Task CycleAndSelfLink_AreRefused_AndNothingIsWritten()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "b"), ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks, ChangeContext.Owner, ct);

        await Assert.ThrowsAsync<LinkCycleException>(() =>
            h.Ubt.AddLinkAsync(new TaskRef("DM-2"), new TaskRef("DM-1"), LinkTypes.Blocks, ChangeContext.Owner, ct));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-1"), "related", ChangeContext.Owner, ct));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), "Not A Type", ChangeContext.Owner, ct));
        Assert.False((await h.Ubt.GetTaskAsync(new TaskRef("DM-1"), ct)).IsBlocked);
    }

    [Fact]
    public async Task RepairBlocked_FixesTamperedFlags()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "b"), ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks, ChangeContext.Owner, ct);
        await h.ExecAsync("UPDATE ubt_Task SET IsBlocked = 0");

        Assert.Equal(1, await h.Ubt.RepairBlockedAsync(ChangeContext.Hub, ct));
        Assert.True((await h.Ubt.GetTaskAsync(new TaskRef("DM-2"), ct)).IsBlocked);
    }

    [Fact]
    public async Task BlockFlip_IsLogged_AndNeedsOwnerTaskIsNeverReady()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "b"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "d", Labels: ["needs-owner"]), ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks, ChangeContext.Owner, ct);
        var flips = (await h.LogAsync()).Where(r =>
            r.Entity == "task" && r.Changed is not null && r.Changed.Contains("\"f\":\"isBlocked\""));
        Assert.Single(flips);
        Assert.Equal(["DM-1"], (await h.Ubt.ReadyAsync("DM", 50, ct)).Select(t => t.DisplayId));
    }

    [Fact]
    public async Task CrossProjectCycle_IsRefused()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        var cs = await h.SeedAsync();
        await h.Ubt.CreateProjectAsync(cs.OrgId, "AG", "Agents Hub", ChangeContext.Owner, ct);
        await h.Ubt.CreateProjectAsync(cs.OrgId, "XY", "Third", ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("AG", "b"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("XY", "c"), ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("AG-1"), LinkTypes.Blocks, ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("AG-1"), new TaskRef("XY-1"), LinkTypes.ParentChild, ChangeContext.Owner,
            ct);

        Assert.True((await h.Ubt.GetTaskAsync(new TaskRef("XY-1"), ct)).IsBlocked);
        await Assert.ThrowsAsync<LinkCycleException>(() =>
            h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("XY-1"), LinkTypes.WaitsFor, ChangeContext.Owner, ct));
        Assert.Single(await h.Ubt.LinksAsync(new TaskRef("DM-1"), ct));
    }

    [Fact]
    public async Task DuplicateLink_ReturnsExistingId_AndWritesNothing()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "b"), ChangeContext.Owner, ct);
        var first = await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks,
            ChangeContext.Owner, ct);
        var logged = (await h.LogAsync()).Count;

        Assert.Equal(first,
            await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks, ChangeContext.Owner,
                ct));
        Assert.Equal(logged, (await h.LogAsync()).Count);

        await h.Ubt.RemoveLinkAsync(first, ChangeContext.Owner, ct);
        Assert.NotEqual(first,
            await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks, ChangeContext.Owner,
                ct));
        Assert.True((await h.Ubt.GetTaskAsync(new TaskRef("DM-2"), ct)).IsBlocked);
    }

    [Fact]
    public async Task ParentChain_FollowsBlockerThroughCloseAndReopen_AndExplainsTheParent()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        foreach (var t in new[] { "blocker", "parent", "child" })
            await h.Ubt.CreateTaskAsync(new NewTask("DM", t), ChangeContext.Owner, ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-2"), new TaskRef("DM-3"), LinkTypes.ParentChild, ChangeContext.Owner,
            ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), LinkTypes.Blocks, ChangeContext.Owner, ct);

        Assert.True((await h.Ubt.GetTaskAsync(new TaskRef("DM-3"), ct)).IsBlocked);
        Assert.Equal(["parent DM-2 is blocked"], await h.Ubt.ExplainBlockedAsync(new TaskRef("DM-3"), ct));

        await h.Ubt.SetStatusAsync(new TaskRef("DM-1"), ItemStatus.Dropped, null, "no longer needed",
            ChangeContext.Owner, ct);
        Assert.False((await h.Ubt.GetTaskAsync(new TaskRef("DM-3"), ct)).IsBlocked);
        Assert.Empty(await h.Ubt.ExplainBlockedAsync(new TaskRef("DM-3"), ct));

        await h.Ubt.SetStatusAsync(new TaskRef("DM-1"), ItemStatus.Open, null, null, ChangeContext.Owner, ct);
        Assert.True((await h.Ubt.GetTaskAsync(new TaskRef("DM-2"), ct)).IsBlocked);
        Assert.True((await h.Ubt.GetTaskAsync(new TaskRef("DM-3"), ct)).IsBlocked);

        await h.Ubt.SetStatusAsync(new TaskRef("DM-3"), ItemStatus.Done, null, null, ChangeContext.Owner, ct);
        Assert.False((await h.Ubt.GetTaskAsync(new TaskRef("DM-3"), ct)).IsBlocked);
    }

    [Fact]
    public async Task Ready_SkipsDeferredClosedAndInProgress_OrdersByPriorityThenNumber()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero));
        await using var h = await UbtTestHost.CreateAsync(time);
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "p2"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "p0", Priority: Priority.P0, Acceptance: "AC1"),
            ChangeContext.Owner, ct);
        var deferred = await h.Ubt.CreateTaskAsync(new NewTask("DM", "later"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "closed", Status: ItemStatus.Done), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "busy", Status: ItemStatus.InProgress), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "p2 again"), ChangeContext.Owner, ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-3"), new TaskPatch(DeferUntil: time.GetUtcNow().AddDays(1)),
            deferred.Revision, ChangeContext.Owner, ct);

        Assert.Equal(["DM-2", "DM-1", "DM-6"], (await h.Ubt.ReadyAsync("DM", 50, ct)).Select(t => t.DisplayId));
        Assert.Equal(["DM-2"], (await h.Ubt.ReadyAsync("DM", 1, ct)).Select(t => t.DisplayId));
        var page = await h.Ubt.ReadyPageAsync("DM", 1, ct);
        Assert.Equal(("DM-2", 2), (Assert.Single(page.Tasks).DisplayId, page.Remaining));

        time.Advance(TimeSpan.FromDays(2));
        Assert.Equal(["DM-2", "DM-1", "DM-3", "DM-6"], (await h.Ubt.ReadyAsync("DM", 50, ct)).Select(t => t.DisplayId));
        await Assert.ThrowsAsync<RefusedException>(() => h.Ubt.ReadyAsync("DM", 201, ct));
        await Assert.ThrowsAsync<RefusedException>(() => h.Ubt.ReadyAsync("DM", 0, ct));
    }

    [Fact]
    public async Task Links_ShowsLiveLinksInBothDirections()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        foreach (var t in new[] { "a", "b", "c" })
            await h.Ubt.CreateTaskAsync(new NewTask("DM", t), ChangeContext.Owner, ct);
        var ab = await h.Ubt.AddLinkAsync(new TaskRef("DM-1"), new TaskRef("DM-2"), "related", ChangeContext.Owner, ct);
        var cb = await h.Ubt.AddLinkAsync(new TaskRef("DM-3"), new TaskRef("DM-2"), LinkTypes.WaitsFor,
            ChangeContext.Owner, ct);
        var ca = await h.Ubt.AddLinkAsync(new TaskRef("DM-3"), new TaskRef("DM-1"), "duplicates", ChangeContext.Owner,
            ct);
        await h.Ubt.RemoveLinkAsync(ca, ChangeContext.Owner, ct);

        Assert.Equal(
            [new LinkView(ab, "DM-1", "DM-2", "related"), new LinkView(cb, "DM-3", "DM-2", LinkTypes.WaitsFor)],
            await h.Ubt.LinksAsync(new TaskRef("DM-2"), ct));
        Assert.False((await h.Ubt.GetTaskAsync(new TaskRef("DM-1"), ct)).IsBlocked);
        Assert.True((await h.Ubt.GetTaskAsync(new TaskRef("DM-3"), ct)).IsBlocked);
        var missing = await Assert.ThrowsAsync<NotFoundException>(() => h.Ubt.RemoveLinkAsync(999, ChangeContext.Owner, ct));
        Assert.Equal("link #999 not found", missing.Message);
    }
}