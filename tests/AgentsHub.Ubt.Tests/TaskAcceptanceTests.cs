namespace AgentsHub.Ubt.Tests;

public sealed class TaskAcceptanceTests
{
    [Theory]
    [InlineData(Priority.P0, null)]
    [InlineData(Priority.P1, null)]
    [InlineData(Priority.P1, "")]
    [InlineData(Priority.P0, "  \n ")]
    public async Task CreateTask_P0OrP1WithoutAcceptance_RefusedAndNothingCreated(Priority priority, string? acceptance)
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var before = (await h.LogAsync()).Count;

        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            h.Ubt.CreateTaskAsync(new NewTask("DM", "urgent", Priority: priority, Acceptance: acceptance),
                ChangeContext.Owner, ct));

        Assert.Contains("--acceptance", refused.Message, StringComparison.Ordinal);
        Assert.Contains(priority.ToString(), refused.Message, StringComparison.Ordinal);
        Assert.Empty(await h.Ubt.ListAsync(new TaskQuery("DM", null, null), ct));
        Assert.Equal(before, (await h.LogAsync()).Count);
    }

    [Theory]
    [InlineData(Priority.P2)]
    [InlineData(Priority.P3)]
    [InlineData(Priority.P4)]
    public async Task CreateTask_P2ToP4WithoutAcceptance_Created(Priority priority)
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();

        var created =
            await h.Ubt.CreateTaskAsync(new NewTask("DM", "later", Priority: priority), ChangeContext.Owner, ct);

        Assert.Equal((priority, (string?)null), (created.Priority, created.Acceptance));
    }

    [Fact]
    public async Task CreateTask_WithAcceptance_StoredAsUpdateStoresIt()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        const string Acceptance = "AC1: WHEN x THEN y. check: test z\nAC2: WHEN a THEN b. check: test c";

        await h.Ubt.CreateTaskAsync(new NewTask("DM", "added", Priority: Priority.P1, Acceptance: Acceptance),
            ChangeContext.Owner, ct);
        var other = await h.Ubt.CreateTaskAsync(new NewTask("DM", "updated"), ChangeContext.Owner, ct);
        await h.Ubt.UpdateTaskAsync(new TaskRef(other.DisplayId), new TaskPatch(Acceptance: Acceptance), other.Revision,
            ChangeContext.Owner, ct);

        Assert.Equal(Acceptance, (await h.Ubt.GetTaskAsync(new TaskRef("DM-1"), ct)).Acceptance);
        Assert.Equal(Acceptance, (await h.Ubt.GetTaskAsync(new TaskRef("DM-2"), ct)).Acceptance);
    }
}