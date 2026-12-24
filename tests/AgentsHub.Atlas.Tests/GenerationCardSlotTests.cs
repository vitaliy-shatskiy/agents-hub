using AgentsHub.Graph;

namespace AgentsHub.Atlas.Tests;

public sealed class GenerationCardSlotTests
{
    private const string Card = "/cards/p2-plan.md";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AtlasSlot Slot(long org, string source, string skill, params string[] scripts)
    {
        return new AtlasSlot(org, "parser:skills", source,
            [.. scripts.Select(s => new EdgeDraft(new NodeRef("skill", skill), "references", new NodeRef("script", s)))],
            []);
    }

    private static async Task<AtlasGenerationView> PushAsync(AtlasTestHost h, Func<string, bool>? cards)
    {
        var snapshot = new AtlasSnapshot([],
            [Slot(h.Work, "/w/open/SKILL.md", "open", "/t/a.js"), Slot(h.Work, Card, "secret", "/t/b.js", "/t/c.js")],
            0, [], [], [], null, h.Personal);
        return (await h.Generations.IngestAsync(h.Graph, snapshot, 0, 0, ChangeContext.Owner, Ct, cardSource: cards))
            .Generation;
    }

    private static async Task<AtlasGenerationView> ReadAsync(AtlasTestHost h, params string[] hidden)
    {
        return Assert.Single((await h.Generations.PageAsync([h.Work], null, 1, Ct, hidden)).Items);
    }

    [Fact]
    public async Task Page_HiddenCard_ItsSlotIsNotCounted()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await PushAsync(h, s => s == Card);

        var hidden = await ReadAsync(h, Card);

        Assert.Equal((1, 1), (hidden.Slots, hidden.Added));
    }

    [Fact]
    public async Task Page_SeenCard_ItsSlotIsCounted()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await PushAsync(h, s => s == Card);

        var seen = await ReadAsync(h);
        var other = await ReadAsync(h, "/cards/someone-else.md");

        Assert.Equal((2, 3), (seen.Slots, seen.Added));
        Assert.Equal((2, 3), (other.Slots, other.Added));
    }

    [Fact]
    public async Task Page_GenerationWithoutCardRows_ReadsAsBefore()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await PushAsync(h, null);

        var old = await ReadAsync(h, Card);

        Assert.Equal((2, 3), (old.Slots, old.Added));
        Assert.Equal(0, await h.Db.ScalarAsync("SELECT count(*) FROM atlas_GenerationSlot"));
    }
}
