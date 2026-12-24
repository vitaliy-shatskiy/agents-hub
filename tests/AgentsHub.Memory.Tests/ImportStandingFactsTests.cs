namespace AgentsHub.Memory.Tests;

public sealed class ImportStandingFactsTests
{
    private const string Alpha = "Alpha fact about the pot.";

    private static string Card(string type, params string[] facts)
    {
        return NamedCard("pot", type, facts);
    }

    private static string NamedCard(string name, string type, params string[] facts)
    {
        return
            $"---\nname: {name}\ndescription: The {name}\nmetadata:\n  type: {type}\n---\n\n# {char.ToUpperInvariant(name[0])}{name[1..]}\n\n{string.Join("\n\n", facts)}\n";
    }

    [Fact]
    public async Task Import_RepeatedWordsWithACreatedAndAMovedFact_StandOnTheOlderMovedFact()
    {
        await using var h = await BackFlowHost.CreateAsync(new Dictionary<string, string>
        { ["pot.md"] = Card("feedback", Alpha) });
        await h.ImportAsync();
        File.WriteAllText(h.PathOf("pot.md"), Card("reference", Alpha, Alpha));
        await h.ImportAsync();
        File.WriteAllText(h.PathOf("lid.md"), NamedCard("lid", "reference", Alpha));
        await h.ImportAsync();
        var (shared, own) = ((await h.FactsAsync("pot.md"))[0].Id, (await h.FactsAsync("pot.md"))[1].Id);
        Assert.Equal(shared, (await h.FactsAsync("lid.md"))[0].Id);

        File.WriteAllText(h.PathOf("pot.md"), Card("feedback", Alpha, Alpha, "Beta fact, new in this edit.", Alpha));
        await h.ImportAsync();
        var ids = (await h.FactsAsync("pot.md")).Where(x => x.Text == Alpha).Select(x => x.Id).ToList();

        Assert.Equal(3, ids.Count);
        Assert.True(ids[0] > own, $"the first position's fact is created: {ids[0]} (own {own}, shared {shared})");
        Assert.Equal([own, own], ids[1..]);
    }

    private static async Task<List<long>> AlphaIdsAfterRetypeAsync(params string[] facts)
    {
        await using var h = await BackFlowHost.CreateAsync(new Dictionary<string, string>
        { ["pot.md"] = Card("feedback", Alpha) });
        await h.ImportAsync();
        File.WriteAllText(h.PathOf("pot.md"), Card("reference", facts));
        await h.ImportAsync();
        return [.. (await h.FactsAsync("pot.md")).Where(x => x.Text == Alpha).Select(x => x.Id)];
    }

    [Fact]
    public async Task Import_RepeatedWordsAfterAFactCreatedPastTheMove_StandOnTheMovedFact()
    {
        var ids = await AlphaIdsAfterRetypeAsync(Alpha, "Beta fact, new in this edit.", Alpha);

        Assert.Equal(2, ids.Count);
        Assert.Equal(ids[0], ids[1]);
    }

    [Fact]
    public async Task Import_RepeatedWordsRightAfterTheMove_GetAFactOfTheirOwn()
    {
        var ids = await AlphaIdsAfterRetypeAsync(Alpha, Alpha);

        Assert.Equal(2, ids.Count);
        Assert.NotEqual(ids[0], ids[1]);
    }
}