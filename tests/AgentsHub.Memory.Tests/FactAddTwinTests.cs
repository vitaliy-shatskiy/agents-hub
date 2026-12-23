namespace AgentsHub.Memory.Tests;

public sealed class FactAddTwinTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ChangeContext Agent = new("s-1", null, null, "claude", null);

    [Fact]
    public async Task AddFact_RefuseTwin_SameWordsLive_RefusedNamingTheTwin_NothingWritten()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var first = await h.Memory.AddFactAsync(h.Fact("Prefers short answers."), Agent, None);

        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.AddFactAsync(h.Fact("prefers  SHORT answers"), true, Agent, None));

        Assert.Equal(
            $"duplicate of {first.DisplayId}: update it with aghub fact update {first.DisplayId} --rev {first.Revision}, or add with --force",
            refused.Message);
        Assert.Single(
            (await h.Memory.ListFactsAsync(new FactQuery(OrgScope.Organisation(h.Personal), h.Personal), None)).Facts);
    }

    [Fact]
    public async Task AddFact_NoRefuseTwin_OrTwinRetired_Adds()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var first = await h.Memory.AddFactAsync(h.Fact("Prefers short answers."), Agent, None);

        var forced = await h.Memory.AddFactAsync(h.Fact("Prefers short answers."), false, Agent, None);
        await h.Memory.RetireFactAsync(new FactRef(first.Id), null, Agent, None);
        await h.Memory.RetireFactAsync(new FactRef(forced.Id), null, Agent, None);
        var after = await h.Memory.AddFactAsync(h.Fact("Prefers short answers."), true, Agent, None);

        Assert.NotEqual(first.Id, forced.Id);
        Assert.NotEqual(forced.Id, after.Id);
    }

    [Fact]
    public async Task AddFact_RefuseTwin_EightAtOnce_OneLands()
    {
        await using var h = await MemoryTestHost.CreateAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            try
            {
                return (await h.Memory.AddFactAsync(h.Fact("Prefers short answers."), true, Agent, None)).Id;
            }
            catch (RefusedException)
            {
                return 0L;
            }
        }));

        Assert.Equal(1, results.Count(id => id != 0));
        Assert.Single(
            (await h.Memory.ListFactsAsync(new FactQuery(OrgScope.Organisation(h.Personal), h.Personal), None)).Facts);
    }
}