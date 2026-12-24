using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public sealed class FixtureWorldTests(FixtureWorld world)
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task Render_UnchangedByTheSpans()
    {
        var names = FixtureWorld.Names(true);
        foreach (var name in names)
        {
            var card = CardRenderer.From(FixtureFiles.Cut(name));
            Assert.Equal(new CardRenderer().Render(card), CardRenderer.RenderWithSpans(card).Text);
        }

        await using var h = await world.CloneAsync(true);
        var cards = await h.ReadAsync(db => db.Cards.ToListAsync());
        Assert.Equal(names.Count, cards.Count);
        foreach (var card in cards)
        {
            var live = await h.ReadAsync(db => StoredCards.LiveAsync(db, card.Id, None));
            Assert.Equal(StoredCards.Render(card, live), StoredCards.RenderWithSpans(card, live).Text);
        }
    }

    [Fact]
    public async Task Flip_RefusedWhileAnyCardDiffers()
    {
        await using var h = await world.CloneAsync(true);
        var trip = await h.Directories.RoundTripAsync(h.Root, None);
        var only = Assert.Single(trip.Differences);
        Assert.Equal(("mixed-endings.md", "line ending"), (Path.GetFileName(only.Path), only.Difference!.Reason));
        Assert.Equal(trip.Files - 1, trip.Equal);
        Assert.False(trip.IsClean);
        var refused =
            await Assert.ThrowsAsync<RefusedException>(() =>
                h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None));
        Assert.Contains("mixed-endings.md", refused.Message, StringComparison.Ordinal);
        Assert.Equal(DirectoryState.Shadow, (await h.Directories.ListAsync(None)).Single().State);
        Assert.Equal(0, await h.GeneratedRowsAsync());
    }
}