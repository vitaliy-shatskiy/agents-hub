using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Paths;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public sealed partial class BackFlowTests
{
    [Fact]
    public async Task Flipped_WorkTermEdit_ClassesTheCardWork_NeverWrittenBackAsPersonal()
    {
        await using var h =
            await BackFlowHost.CreateAsync(terms: new Dictionary<string, string>(StringComparer.Ordinal) { ["contoso"] = "Acme" });
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        var edited = Edit(BackFlowHost.Kettle, "every month", "every month, Contoso filters only");
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), edited, Ct);
        await h.ChangedAsync("kettle.md");
        var card = await h.ReadAsync(db => db.Cards.SingleAsync(Ct));
        Assert.Equal(h.Work, card.OrgId);
        await h.SetTextInDbAsync(await h.FactIdAsync(Dry), "Never let it boil dry.");
        var pass = await h.Directories.WriteAsync(h.Root, ChangeContext.Hub, None);
        Assert.Contains("work-class", Assert.Single(pass.Skipped).Reason, StringComparison.Ordinal);
        Assert.Equal(edited, await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct));
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), BackFlowHost.Kettle, Ct);
        await h.ChangedAsync("kettle.md");
        Assert.Equal(h.Personal, (await h.ReadAsync(db => db.Cards.SingleAsync(Ct))).OrgId);
    }

    private static async Task<BackFlowHost> RaisedAsync(IWorkTermMatcher? matcher = null)
    {
        var h = await BackFlowHost.CreateAsync(terms: Contoso, matcher: matcher);
        await h.ImportAsync();
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), Raised, Ct);
        await h.ChangedAsync("kettle.md");
        Assert.Equal(h.Work, (await h.ReadAsync(db => db.Cards.SingleAsync(Ct))).OrgId);
        return h;
    }

    [Fact]
    public async Task WorkTermGone_FullRead_LowersTheCardToItsPersonalRoot_LoggedAsTheRaise()
    {
        await using var h = await RaisedAsync();
        var card = await h.ReadAsync(db => db.Cards.SingleAsync(Ct));
        var raise = (await h.Db.LogAsync()).Last(r => string.Equals(r.Entity, "card", StringComparison.Ordinal) && r.EntityId == card.Id);
        Assert.Equal(h.Work, raise.OrgId);
        var mark = (await h.Db.LogAsync()).Count;
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), BackFlowHost.Kettle, Ct);
        await h.ChangedAsync("kettle.md");
        Assert.Equal(h.Personal, (await h.ReadAsync(db => db.Cards.SingleAsync(Ct))).OrgId);
        var live = await h.ReadAsync(db =>
            (from x in db.CardFacts
             where !x.IsRemoved
             join f in db.Facts on x.FactId equals f.Id
             select new { x.OrgId, Fact = f.OrgId })
            .ToListAsync(Ct));
        Assert.All(live, x => Assert.Equal((h.Personal, h.Personal), (x.OrgId, x.Fact)));
        var lowering = Assert.Single((await h.Db.LogAsync()).Skip(mark),
            r => string.Equals(r.Entity, "card", StringComparison.Ordinal) && r.EntityId == card.Id);
        Assert.Equal((raise.Op, h.Personal), (lowering.Op, lowering.OrgId));
        Assert.Contains("\"f\":\"orgId\"", lowering.Changed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WorkTermGone_PartialRead_KeepsTheCardWork_UntilAFullRead()
    {
        // the root's index could not be read in this pass: a line of it may name a work term, so nothing is lowered
        await using var h = await RaisedAsync();
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), BackFlowHost.Kettle, Ct);
        using (new FileStream(h.PathOf("MEMORY.md"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await h.ChangedAsync("kettle.md");
        }

        Assert.Equal(h.Work, (await h.ReadAsync(db => db.Cards.SingleAsync(Ct))).OrgId);
        await h.BackFlow.RescanAsync(ChangeContext.Hub, None);
        Assert.Equal(h.Personal, (await h.ReadAsync(db => db.Cards.SingleAsync(Ct))).OrgId);
    }

    [Fact]
    public async Task WorkTermLeftInTheIndexLine_KeepsTheCardWork()
    {
        // the word left the card's text but stays in the index line that lists it: what the card contributes still names it
        await using var h = await RaisedAsync();
        await File.WriteAllTextAsync(h.PathOf("MEMORY.md"), "# Memory\n\n- [Kettle](kettle.md) — the Contoso kettle\n", Ct);
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), BackFlowHost.Kettle, Ct);
        await h.ChangedAsync("kettle.md");
        Assert.Equal(h.Work, (await h.ReadAsync(db => db.Cards.SingleAsync(Ct))).OrgId);
    }

    [Fact]
    public async Task WorkTermGone_OnAWorkRoot_KeepsTheRootsOrganisation()
    {
        await using var h = await BackFlowHost.CreateAsync(secondRoot: true, secondOrg: "Acme", terms: Contoso);
        var pot = Path.Combine(h.Other, "pot.md");
        var text = Edit(BackFlowHost.Kettle, "name: kettle", "name: pot");
        await File.WriteAllTextAsync(pot, text, Ct);
        await h.ImportAsync();
        var real = RealPaths.Resolve(pot);
        Assert.Equal(h.Work, (await h.ReadAsync(db => db.Cards.SingleAsync(c => c.RealPath == real, Ct))).OrgId);
        await File.WriteAllTextAsync(pot, Edit(text, "every month", "every month, Contoso filters only"), Ct);
        await h.BackFlow.FileChangedAsync(pot, ChangeContext.Hub, None);
        await File.WriteAllTextAsync(pot, text, Ct);
        await h.BackFlow.FileChangedAsync(pot, ChangeContext.Hub, None);
        Assert.Equal(h.Work, (await h.ReadAsync(db => db.Cards.SingleAsync(c => c.RealPath == real, Ct))).OrgId);
    }

    [Fact]
    public async Task WorkTermGone_TermListUnavailable_KeepsTheCardWork()
    {
        // a term list that did not load says nothing about the words: fail closed toward work
        var terms = new LosableTerms(new WorkTermMatcher(Contoso));
        await using var h = await RaisedAsync(terms);
        terms.Lost = true;
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), BackFlowHost.Kettle, Ct);
        await h.ChangedAsync("kettle.md");
        Assert.Equal(h.Work, (await h.ReadAsync(db => db.Cards.SingleAsync(Ct))).OrgId);
    }

    [Fact]
    public async Task WorkTermGone_TermListUnavailable_OwnersImportKeepsTheCardWork()
    {
        // the owner's import lowers to what it reads, but with no term list it cannot read that the words name none: fail closed
        var terms = new LosableTerms(new WorkTermMatcher(Contoso));
        await using var h = await RaisedAsync(terms);
        terms.Lost = true;
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), BackFlowHost.Kettle, Ct);
        await h.ImportAsync();
        Assert.Equal(h.Work, (await h.ReadAsync(db => db.Cards.SingleAsync(Ct))).OrgId);
        terms.Lost = false;
        await h.ImportAsync();
        Assert.Equal(h.Personal, (await h.ReadAsync(db => db.Cards.SingleAsync(Ct))).OrgId);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task WorkTermGone_CardHoldsAHubWrittenWorkFact_CardAndFactStayWork()
    {
        var (h, real, added) = await HubWrittenWorkFactAsync();
        await using var _ = h;
        await h.BackFlow.RescanAsync(ChangeContext.Hub, None);
        Assert.Equal(h.Work, (await h.ReadAsync(db => db.Cards.SingleAsync(c => c.RealPath == real, Ct))).OrgId);
        Assert.Equal(h.Work,
            await h.ReadAsync(db => db.Facts.Where(f => f.Id == added).Select(f => f.OrgId).SingleAsync(Ct)));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task WorkTermGone_CardHoldsAHubWrittenWorkFact_OwnersImportKeepsCardAndFactWork()
    {
        var (h, real, added) = await HubWrittenWorkFactAsync();
        await using var _ = h;
        await h.ImportAsync();
        Assert.Equal(h.Work, (await h.ReadAsync(db => db.Cards.SingleAsync(c => c.RealPath == real, Ct))).OrgId);
        Assert.Equal(h.Work,
            await h.ReadAsync(db => db.Facts.Where(f => f.Id == added).Select(f => f.OrgId).SingleAsync(Ct)));
    }

    private static async Task<(BackFlowHost Host, string RealPath, long Added)> HubWrittenWorkFactAsync()
    {
        // the hub writes work text only into a card a work directory shows, so the work root shows the personal one through a junction while the fact is added
        var h = await BackFlowHost.CreateAsync(secondRoot: true, secondOrg: "Acme", terms: Contoso);
        await h.ImportAsync();
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), Raised, Ct);
        await h.BackFlow.RescanAsync(ChangeContext.Hub, None);
        var link = Path.Combine(h.Other, "shared");
        ImportTests.Junction(link, h.Root);
        await h.BackFlow.RescanAsync(ChangeContext.Hub, None);
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        await h.Directories.FlipAsync(h.Other, ChangeContext.Owner, None);
        var real = (await h.ReadAsync(db => db.Cards.SingleAsync(c => c.RealPath.EndsWith("kettle.md"), Ct))).RealPath;
        var added = await h.Memory.AddFactAsync(
            new NewFact(h.Work, null, FactType.Feedback, "Descale it every week.", Card: real),
            new ChangeContext("s-1", null, null, "claude", null), None);
        Assert.Empty(await h.Directories.WriteCardsAsync([real], ChangeContext.Hub, None));
        Assert.Contains("Descale it every week.", await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct), StringComparison.Ordinal);
        Directory.Delete(link);
        await File.WriteAllTextAsync(h.PathOf("kettle.md"),
            (await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct)).Replace(", Contoso filters only", "", StringComparison.Ordinal), Ct);
        Assert.DoesNotContain("Contoso", await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct), StringComparison.OrdinalIgnoreCase);
        return (h, real, added.Id);
    }

    private sealed class LosableTerms(IWorkTermMatcher terms) : IWorkTermMatcher
    {
        public bool Lost { get; set; }

        public bool Loaded => !Lost && terms.Loaded;

        public bool LoadFailed => Lost || terms.LoadFailed;

        public string? MatchedOrg(string text)
        {
            return Lost ? null : terms.MatchedOrg(text);
        }

        public WorkTermHit? Match(string text)
        {
            return Lost ? null : terms.Match(text);
        }
    }
}
