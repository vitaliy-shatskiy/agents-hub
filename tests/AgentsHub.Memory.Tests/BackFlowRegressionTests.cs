using AgentsHub.Memory.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public sealed class BackFlowRegressionTests
{
    private const string Tea2 =
        "---\nname: tea2\ndescription: Tea\nmetadata:\n  type: user\n---\n\nThe owner drinks green tea.\n";

    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ChangeContext Agent = new("s-1", null, null, "claude", null);

    private static Task<long> OrgOfAsync(BackFlowHost h, string name)
    {
        return h.ReadAsync(db => db.Cards.Where(c => c.RealPath.EndsWith(name)).Select(c => c.OrgId).SingleAsync());
    }

    [Fact]
    public async Task NewCard_SingleRootPass_NoUnreadRootShowsIt_KeepsItsRootsOrganisation()
    {
        // one root of two is read; the other is listed and does not show the card, so nothing unread names it
        await using var h = await BackFlowHost.CreateAsync(secondRoot: true,
            terms: new Dictionary<string, string> { ["contoso"] = "Acme" });
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        File.WriteAllText(h.PathOf("tea2.md"), Tea2);
        await h.ChangedAsync("tea2.md");
        var card = await h.ReadAsync(db =>
            db.Cards.Where(c => c.RealPath.EndsWith("tea2.md")).Select(c => new { c.OrgId, c.HeldFromOrgId })
                .SingleAsync());
        Assert.Equal((h.Personal, (long?)null), (card.OrgId, card.HeldFromOrgId));
        Assert.All(await h.ReadAsync(db => (from c in db.Cards
                                            where c.RealPath.EndsWith("tea2.md")
                                            join cf in db.CardFacts on c.Id equals cf.CardId
                                            join f in db.Facts on cf.FactId equals f.Id
                                            select new { Position = cf.OrgId, Fact = f.OrgId }).ToListAsync()),
            x => Assert.Equal((h.Personal, h.Personal), (x.Position, x.Fact)));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task NewCard_PartialPassClassesItStrictest_FullRescanLowersIt()
    {
        await using var h = await BackFlowHost.CreateAsync(secondRoot: true,
            terms: new Dictionary<string, string> { ["contoso"] = "Acme" });
        // the other (personal) root shows the first through a junction: its index, unread in a pass of the first, may name a card there
        ImportTests.Junction(Path.Combine(h.Other, "shared"), h.Root);
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        File.WriteAllText(h.PathOf("tea2.md"), Tea2);
        await h.ChangedAsync("tea2.md");
        // one root read of two: the other shows the card and may name it by a work term, so it is classed the strictest
        var afterPing = await OrgOfAsync(h, "tea2.md");
        File.WriteAllText(h.PathOf("tea2.md"), Tea2 + "\nThe owner drinks it at noon.\n");
        await h.ChangedAsync("tea2.md");
        var afterSecondPing = await OrgOfAsync(h, "tea2.md");
        await h.BackFlow.RescanAsync(ChangeContext.Hub, None);
        var afterRescan = await OrgOfAsync(h, "tea2.md");
        Assert.Equal((h.Work, h.Work, h.Personal), (afterPing, afterSecondPing, afterRescan));
        Assert.All(await h.ReadAsync(db => (from c in db.Cards
                                            where c.RealPath.EndsWith("tea2.md")
                                            join cf in db.CardFacts on c.Id equals cf.CardId
                                            join f in db.Facts on cf.FactId equals f.Id
                                            select new { Position = cf.OrgId, Fact = f.OrgId }).ToListAsync()),
            x => Assert.Equal((h.Personal, h.Personal), (x.Position, x.Fact)));
    }

    [Fact]
    public async Task NewCard_RaisedByATerm_FullReadLowersItOnceTheTermIsGone()
    {
        await using var h = await BackFlowHost.CreateAsync(secondRoot: true,
            terms: new Dictionary<string, string> { ["contoso"] = "Acme" });
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        File.WriteAllText(h.PathOf("tea2.md"), Tea2.Replace("green tea", "Contoso tea", StringComparison.Ordinal));
        await h.ChangedAsync("tea2.md");
        var raised = await OrgOfAsync(h, "tea2.md");
        // the term goes away: the pass of the card's root reads one root of two and the other may show it under a work name, so it stays work until a rescan reads every root
        File.WriteAllText(h.PathOf("tea2.md"), Tea2);
        await h.ChangedAsync("tea2.md");
        var afterPing = await OrgOfAsync(h, "tea2.md");
        await h.BackFlow.RescanAsync(ChangeContext.Hub, None);
        Assert.Equal((h.Work, h.Work, h.Personal), (raised, afterPing, await OrgOfAsync(h, "tea2.md")));
    }

    [Fact]
    public async Task NewCard_HeldWhileARootIsAbsent_RescanReadingEveryRootLowersIt_NotBefore()
    {
        await using var h = await BackFlowHost.CreateAsync(secondRoot: true);
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        Directory.Delete(h.Other);
        File.WriteAllText(h.PathOf("tea2.md"), Tea2);
        await h.BackFlow.RescanAsync(ChangeContext.Hub, None);
        Assert.Equal(h.Work,
            await OrgOfAsync(h, "tea2.md"));
        Directory.CreateDirectory(h.Other);
        await h.BackFlow.RescanAsync(ChangeContext.Hub, None);
        Assert.Equal(h.Personal, await OrgOfAsync(h, "tea2.md"));
    }

    [Fact]
    public async Task WorkFact_IntoAFlippedPersonalOnlyCard_RefusedAtWrite_CardStaysPersonal()
    {
        await using var h =
            await BackFlowHost.CreateAsync(terms: new Dictionary<string, string> { ["contoso"] = "Acme" });
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        var real = (await h.ReadAsync(db => db.Cards.SingleAsync())).RealPath;
        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.AddFactAsync(new NewFact(h.Personal, null, FactType.Feedback, "Contoso filters only.", Card: real),
                Agent, None));
        Assert.Contains("only personal directories show", refused.Message, StringComparison.Ordinal);
        var dry = await h.FactIdAsync("Never boil it dry.");
        var fact = await h.Memory.GetFactAsync(new FactRef(dry), None);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.UpdateFactAsync(new FactRef(dry), new FactPatch("Never boil it dry, Contoso says."), fact.Revision,
                ChangeContext.Hub, None));
        Assert.Equal(h.Personal, (await h.ReadAsync(db => db.Cards.SingleAsync())).OrgId);
        Assert.Equal(BackFlowHost.Kettle, File.ReadAllText(h.PathOf("kettle.md")));
        await h.Memory.AddFactAsync(
            new NewFact(h.Personal, null, FactType.Feedback, "Unplug it after use.", Card: real), Agent, None);
        Assert.Empty(await h.Directories.WriteCardsAsync([real], ChangeContext.Hub, None));
        Assert.Contains("Unplug it after use.", File.ReadAllText(h.PathOf("kettle.md")), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task HeldCard_HubWriteRefused_UntilARescanReadsEveryRoot()
    {
        await using var h = await BackFlowHost.CreateAsync(secondRoot: true);
        // the other root shows the card, so a pass of the first alone holds it; the junction goes before the rescan because the hub refuses a write to a card a shadow root shows
        var link = Path.Combine(h.Other, "shared");
        ImportTests.Junction(link, h.Root);
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        File.WriteAllText(h.PathOf("tea2.md"), Tea2);
        await h.ChangedAsync("tea2.md");
        var real = (await h.ReadAsync(db => db.Cards.SingleAsync(c => c.RealPath.EndsWith("tea2.md")))).RealPath;
        var add = new NewFact(h.Personal, null, FactType.User, "The owner likes it hot.", Card: real);
        var refused = await Assert.ThrowsAsync<RefusedException>(() => h.Memory.AddFactAsync(add, Agent, None));
        Assert.Contains("until a rescan", refused.Message, StringComparison.Ordinal);
        Directory.Delete(link);
        await h.BackFlow.RescanAsync(ChangeContext.Hub, None);
        await h.Memory.AddFactAsync(add, Agent, None);
        Assert.Empty(await h.Directories.WriteCardsAsync([real], ChangeContext.Hub, None));
        Assert.Contains("The owner likes it hot.", File.ReadAllText(h.PathOf("tea2.md")), StringComparison.Ordinal);
    }
}