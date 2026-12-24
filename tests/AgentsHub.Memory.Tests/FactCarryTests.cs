using AgentsHub.Memory.Freshness;

namespace AgentsHub.Memory.Tests;

public class FactCarryTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ChangeContext Agent = new("s-1", null, null, "claude", null);

    [Fact]
    public async Task UpdateText_SuccessorKeepsEveryStaleReason_OnlyVerificationClearsThem()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: new TwoChecks());
        var f = await h.Memory.AddFactAsync(
            h.Fact("The valve is behind the panel.") with { CheckId = "file-exists", CheckArgs = "{}" }, Agent, None);
        await h.Memory.MarkStaleAsync([f.Id], "cited src/valve.cs changed", ChangeContext.Hub, None);
        await h.Memory.MarkStaleAsync([f.Id], "check file-exists: gone", ChangeContext.Hub, None);
        var marked = await h.Memory.GetFactAsync(new FactRef(f.Id), None);

        var next = await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch("The valve sits behind the panel."),
            marked.Revision, Agent, None);
        Assert.Equal((f.Id, true, marked.StaleReason), (next.SupersedesId, next.IsStale, next.StaleReason));

        await h.Memory.MarkCheckedAsync(next.Id, DateTimeOffset.UtcNow, ChangeContext.Hub, None);
        var checkedOnce = await h.Memory.GetFactAsync(new FactRef(next.Id), None);
        Assert.Equal((true, "cited src/valve.cs changed"), (checkedOnce.IsStale, checkedOnce.StaleReason));
        await h.Memory.MarkVerifiedAsync(next.Id, DateTimeOffset.UtcNow, ChangeContext.Owner, None);
        Assert.False((await h.Memory.GetFactAsync(new FactRef(next.Id), None)).IsStale);
    }

    [Fact]
    public async Task UpdateTextAndClearCheck_StaysStale_TheCheckStaysCleared()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: new TwoChecks());
        var f = await h.Memory.AddFactAsync(
            h.Fact("The fuse is in the hall.") with { CheckId = "file-exists", CheckArgs = "{}", Kind = "rule" }, Agent,
            None);
        await h.Memory.MarkStaleAsync([f.Id], "cited docs/fuse.md changed", ChangeContext.Hub, None);
        var marked = await h.Memory.GetFactAsync(new FactRef(f.Id), None);

        var next = await h.Memory.UpdateFactAsync(new FactRef(f.Id),
            new FactPatch("The fuse box is in the hall.", CheckId: "", Kind: ""),
            marked.Revision, Agent, None);
        Assert.Equal((true, "cited docs/fuse.md changed", (string?)null, (string?)null),
            (next.IsStale, next.StaleReason, next.CheckId, next.Kind));
    }

    [Fact]
    public async Task Merge_BothHaveChecks_KeepsTheKeptCheck_RecordsTheDroppedOne()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: new TwoChecks());
        var keep = await h.Memory.AddFactAsync(
            h.Fact("The modem is upstairs.") with { CheckId = "file-exists", CheckArgs = "{\"path\":\"a\"}" }, Agent,
            None);
        var drop = await h.Memory.AddFactAsync(
            h.Fact("the modem is upstairs") with { CheckId = "url-ok", CheckArgs = "{\"url\":\"b\"}" }, Agent, None);
        await h.Memory.MergeFactsAsync(new FactRef(keep.Id), new FactRef(drop.Id), ChangeContext.Owner, None);

        var kept = await h.Memory.GetFactAsync(new FactRef(keep.Id), None);
        Assert.Equal(("file-exists", "{\"path\":\"a\"}"), (kept.CheckId, kept.CheckArgs));
        var dropped = await h.Memory.GetFactAsync(new FactRef(drop.Id), None);
        Assert.Equal((keep.Id, "url-ok", "{\"url\":\"b\"}"),
            (dropped.MergedIntoId, dropped.CheckId, dropped.CheckArgs));
        Assert.Equal($"merged into F-{keep.Id}; its check url-ok was not kept: F-{keep.Id} has its own (file-exists)",
            dropped.RetireReason);
    }

    private sealed class TwoChecks : ICheckRegistry
    {
        public IReadOnlyList<string> Ids => ["file-exists", "url-ok"];

        public ICheck? Find(string id)
        {
            return Ids.Contains(id) ? new Check(id) : null;
        }

        private sealed class Check(string id) : ICheck
        {
            public string Id => id;

            public string? Validate(string? argsJson)
            {
                return null;
            }

            public Task<CheckOutcome> RunAsync(string? argsJson, CancellationToken ct)
            {
                return Task.FromResult(new CheckOutcome(true, ""));
            }
        }
    }
}