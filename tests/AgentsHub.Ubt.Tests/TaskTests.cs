namespace AgentsHub.Ubt.Tests;

public class TaskTests
{
    [Fact]
    public async Task SetStatusMany_OneUnknownRef_ClosesNothing()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "b"), ChangeContext.Owner, ct);
        var before = (await h.LogAsync()).Count;
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Ubt.SetStatusManyAsync([new TaskRef("DM-1"), new TaskRef("DM-9"), new TaskRef("DM-2")], ItemStatus.Done,
                "shipped", "where: x", ChangeContext.Owner, ct));
        Assert.All(await h.Ubt.ListAsync(new TaskQuery("DM", null, null), ct),
            t => Assert.Equal(ItemStatus.Open, t.Status));
        Assert.Empty(await h.Ubt.NotesAsync(new TaskRef("DM-1"), ct));
        Assert.Equal(before, (await h.LogAsync()).Count);
    }

    [Fact]
    public async Task SetStatusMany_ClosesEveryTask_WithReasonAndNote()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "b"), ChangeContext.Owner, ct);
        var closed = await h.Ubt.SetStatusManyAsync([new TaskRef("DM-1"), new TaskRef("DM-2")], ItemStatus.Done,
            "shipped", "where: x", ChangeContext.Owner, ct);
        Assert.Equal(["DM-1", "DM-2"], closed.Select(t => t.DisplayId));
        Assert.All(closed, t => Assert.Equal(("shipped", ItemStatus.Done), (t.ClosedReason, t.Status)));
        Assert.Equal("where: x", Assert.Single(await h.Ubt.NotesAsync(new TaskRef("DM-2"), ct)).Text);
    }

    [Fact]
    public async Task UpdateWithStaleRevision_IsConflict_AndNothingChanges()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var t = await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("b"), t.Revision, ChangeContext.Owner, ct);
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch("c"), t.Revision, ChangeContext.Owner, ct));
        Assert.Equal("b", (await h.Ubt.GetTaskAsync(new TaskRef("DM-1"), ct)).Title);
    }

    [Fact]
    public async Task Claim_ByOtherSession_IsRefusedUnlessForced()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        var s1 = ChangeContext.Owner with { Session = "s1", Agent = "a" };
        var s2 = ChangeContext.Owner with { Session = "s2", Agent = "a" };
        Assert.Equal(ItemStatus.InProgress, (await h.Ubt.ClaimAsync(new TaskRef("DM-1"), false, s1, ct)).Status);
        await Assert.ThrowsAsync<RefusedException>(() => h.Ubt.ClaimAsync(new TaskRef("DM-1"), false, s2, ct));
        Assert.Equal("s2", (await h.Ubt.ClaimAsync(new TaskRef("DM-1"), true, s2, ct)).ClaimedBy);
    }

    [Fact]
    public async Task AgentCreatedTask_GetsByAgentLabel_OwnerTaskDoesNot()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var a = await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner with { Agent = "claude-code" },
            ct);
        var o = await h.Ubt.CreateTaskAsync(new NewTask("DM", "o"), ChangeContext.Owner, ct);
        Assert.Contains("by-agent", a.Labels);
        Assert.DoesNotContain("by-agent", o.Labels);
    }

    [Fact]
    public async Task CloseAndReopen_SetAndClearClosedFields()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        var done = await h.Ubt.SetStatusAsync(new TaskRef("DM-1"), ItemStatus.Done, null, "shipped",
            ChangeContext.Owner, ct);
        Assert.Equal("shipped", done.ClosedReason);
        Assert.NotNull(done.ClosedAt);
        var open = await h.Ubt.SetStatusAsync(new TaskRef("DM-1"), ItemStatus.Open, null, null, ChangeContext.Owner,
            ct);
        Assert.Null(open.ClosedAt);
        Assert.Null(open.ClosedReason);
    }

    [Fact]
    public async Task Claim_ClosedTask_IsRefused_AndRelease_ByOtherNeedsForce()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "b", Status: ItemStatus.Done), ChangeContext.Owner, ct);
        var s1 = ChangeContext.Owner with { Session = "s1" };
        var s2 = ChangeContext.Owner with { Session = "s2" };
        await Assert.ThrowsAsync<RefusedException>(() => h.Ubt.ClaimAsync(new TaskRef("DM-2"), true, s1, ct));
        await h.Ubt.ClaimAsync(new TaskRef("DM-1"), false, s1, ct);
        await Assert.ThrowsAsync<RefusedException>(() => h.Ubt.ReleaseAsync(new TaskRef("DM-1"), false, s2, ct));
        var released = await h.Ubt.ReleaseAsync(new TaskRef("DM-1"), true, s2, ct);
        Assert.Equal((ItemStatus.Open, (string?)null), (released.Status, released.ClaimedBy));
    }

    [Fact]
    public async Task CreateWithNotes_AndAddNote_ShowWhoWroteThem()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a", Notes: ["first"]), ChangeContext.Owner, ct);
        await h.Ubt.AddNoteAsync(new TaskRef("#1"), "second", ChangeContext.Owner with { Session = "s9", Agent = "a" },
            ct);
        var notes = await h.Ubt.NotesAsync(new TaskRef("DM-1"), ct);
        Assert.Equal([("first", "owner"), ("second", "s9")], notes.Select(n => (n.Text, n.By)));
    }

    [Fact]
    public async Task SetLabel_AddsOnce_AndRemoves()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        await h.Ubt.CreateTaskAsync(new NewTask("DM", "a", Labels: ["needs-owner"]), ChangeContext.Owner, ct);
        await h.Ubt.SetLabelAsync(new TaskRef("DM-1"), "needs-owner", true, ChangeContext.Owner, ct);
        await h.Ubt.SetLabelAsync(new TaskRef("DM-1"), "infra", true, ChangeContext.Owner, ct);
        Assert.Equal(["infra", "needs-owner"], (await h.Ubt.GetTaskAsync(new TaskRef("DM-1"), ct)).Labels);
        await h.Ubt.SetLabelAsync(new TaskRef("DM-1"), "needs-owner", false, ChangeContext.Owner, ct);
        Assert.Equal(["infra"], (await h.Ubt.GetTaskAsync(new TaskRef("DM-1"), ct)).Labels);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.SetLabelAsync(new TaskRef("DM-1"), "Bad Label", true, ChangeContext.Owner, ct));
    }

    [Fact]
    public async Task List_FiltersByStatusAndLabel_PagesByNumber()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        foreach (var i in Enumerable.Range(1, 5))
            await h.Ubt.CreateTaskAsync(new NewTask("DM", $"t{i}", Labels: i % 2 == 0 ? ["even"] : null),
                ChangeContext.Owner, ct);
        await h.Ubt.SetStatusAsync(new TaskRef("DM-3"), ItemStatus.Done, null, null, ChangeContext.Owner, ct);

        var page1 = await h.Ubt.ListAsync(new TaskQuery("DM", [ItemStatus.Open], null, 2), ct);
        var page2 = await h.Ubt.ListAsync(new TaskQuery("DM", [ItemStatus.Open], null, 2, 2), ct);
        var even = await h.Ubt.ListAsync(new TaskQuery(null, null, "even"), ct);

        Assert.Equal(["DM-1", "DM-2"], page1.Select(t => t.DisplayId));
        Assert.Equal(["DM-4", "DM-5"], page2.Select(t => t.DisplayId));
        Assert.Equal(["DM-2", "DM-4"], even.Select(t => t.DisplayId));
        await Assert.ThrowsAsync<RefusedException>(() => h.Ubt.ListAsync(new TaskQuery(null, null, null, 201), ct));
    }

    [Fact]
    public async Task GetTask_UnknownOrPlaceholder_IsNotFoundOrRefused()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var missing = await Assert.ThrowsAsync<NotFoundException>(() => h.Ubt.GetTaskAsync(new TaskRef("DM-7"), ct));
        Assert.Equal("task DM-7 not found", missing.Message);
        await Assert.ThrowsAsync<RefusedException>(() => h.Ubt.GetTaskAsync(new TaskRef("DM-?a1b2c3"), ct));
        await Assert.ThrowsAsync<RefusedException>(() => h.Ubt.GetTaskAsync(new TaskRef("dm-1"), ct));
    }

    [Theory]
    [InlineData("DM-12", true)]
    [InlineData("AB12-3", true)]
    [InlineData("DM-?a1b2c3", true)]
    [InlineData("#123", true)]
    [InlineData("DM-", false)]
    [InlineData("dm-", false)]
    [InlineData("#", false)]
    [InlineData("12", false)]
    [InlineData("DM-1 ", false)]
    public void TaskRefParse_AcceptsOnlyTheThreeForms(string text, bool valid)
    {
        if (valid)
            Assert.Equal(text, TaskRef.Parse(text).Text);
        else
            Assert.Throws<RefusedException>(() => TaskRef.Parse(text));
    }

    [Theory]
    [InlineData("dm-12", "DM-12")]
    [InlineData("Ab12-3", "AB12-3")]
    [InlineData("dm-?a1b2c3", "DM-?a1b2c3")]
    public void TaskRefParse_LowercaseKey_IsTheSameId(string text, string canonical)
    {
        Assert.Equal(canonical, TaskRef.Parse(text).Text);
    }
}