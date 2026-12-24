using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;

namespace AgentsHub.Memory.Tests;

public class FactStoreTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ChangeContext Agent = new("s-1", null, null, "claude", null);

    [Fact]
    public async Task Add_Get_RoundTrip()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var added = await h.Memory.AddFactAsync(new NewFact(h.Personal, null, FactType.Project, "Line one.\nLine two.",
            "because.", "always.",
            "rule"), Agent, None);
        var got = await h.Memory.GetFactAsync(FactRef.Parse(added.DisplayId), None);
        Assert.Equal(("Line one.\nLine two.", "because.", "always.", "rule", FactType.Project),
            (got.Text, got.Why, got.HowToApply, got.Kind, got.Type));
        Assert.Equal(("agent", "s-1", 1L), (got.SourceKind, got.SourceRef, got.Revision));
        Assert.Null(got.ValidTo);
        Assert.Empty(got.Cards);
        Assert.Equal("F-" + got.Id, got.DisplayId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1\n2\n3\n4")]
    public async Task Add_TextEmptyOrOver3Lines_Refused(string text)
    {
        await using var h = await MemoryTestHost.CreateAsync();
        await Assert.ThrowsAsync<RefusedException>(() => h.Memory.AddFactAsync(h.Fact(text), Agent, None));
        Assert.Equal(0, await h.Db.ScalarAsync("SELECT count(*) FROM mem_Fact"));
    }

    [Fact]
    public async Task Add_UnknownOrgCardKindOrCheck_Refused()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => h.Memory.AddFactAsync(h.Fact("x", 999), Agent, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.AddFactAsync(h.Fact("x", card: "no-such"), Agent, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.AddFactAsync(h.Fact("x") with { Kind = "Not Kebab" }, Agent, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.AddFactAsync(h.Fact("x") with { CheckId = "file-exists" }, Agent, None));
    }

    [Fact]
    public async Task Add_ToAFlippedCard_JoinsAsItsLastFact()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("kettle", DirectoryState.Flipped);
        var a = await h.Memory.AddFactAsync(h.Fact("One.", card: "kettle"), Agent, None);
        var b = await h.Memory.AddFactAsync(h.Fact("Two.", card: "/mem/Flipped/kettle.md"), Agent, None);
        Assert.Equal(["/mem/Flipped/kettle.md"], b.Cards);
        Assert.Equal([(a.Id, 0), (b.Id, 1)], (await h.CardFactsAsync(card)).Select(x => (x.FactId, x.Ordinal)));
    }

    [Fact]
    public async Task Add_PersonalFactToAWorkCard_IsWorkClass()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("vpn", DirectoryState.Flipped, h.Work);
        var f = await h.Memory.AddFactAsync(h.Fact("The VPN drops at night.", card: "vpn"), Agent, None);
        Assert.Equal(h.Work, f.OrgId);
        Assert.Equal(h.Work, Assert.Single(await h.CardFactsAsync(card)).OrgId);
    }

    [Fact]
    public async Task Update_NewText_Supersedes_KeepsCardPositions()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("kettle", DirectoryState.Flipped);
        var first = await h.Memory.AddFactAsync(h.Fact("First.", card: "kettle"), Agent, None);
        var old = await h.Memory.AddFactAsync(h.Fact("Old text.", card: "kettle"), Agent, None);
        var third = await h.Memory.AddFactAsync(h.Fact("Third.", card: "kettle"), Agent, None);

        var next = await h.Memory.UpdateFactAsync(FactRef.Parse(old.DisplayId), new FactPatch("New text."),
            old.Revision, Agent, None);

        Assert.NotEqual(old.Id, next.Id);
        Assert.Equal((old.Id, "New text."), (next.SupersedesId, next.Text));
        var retired = await h.Memory.GetFactAsync(new FactRef(old.Id), None);
        Assert.NotNull(retired.ValidTo);
        Assert.Empty(retired.Cards);
        Assert.Equal(["/mem/Flipped/kettle.md"], next.Cards);
        var positions = (await h.CardFactsAsync(card)).Where(x => !x.IsRemoved).OrderBy(x => x.Ordinal)
            .Select(x => x.FactId);
        Assert.Equal([first.Id, next.Id, third.Id], positions);
    }

    [Fact]
    public async Task Update_KindOnly_InPlace()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var f = await h.Memory.AddFactAsync(h.Fact("Text."), Agent, None);
        var u = await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(Kind: "rule", Text: "Text."),
            f.Revision, Agent, None);
        Assert.Equal((f.Id, "rule", 2L), (u.Id, u.Kind, u.Revision));
        Assert.Null(u.SupersedesId);
    }

    [Fact]
    public async Task Update_RetiredFact_Refused()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var f = await h.Memory.AddFactAsync(h.Fact("Text."), Agent, None);
        await h.Memory.RetireFactAsync(new FactRef(f.Id), null, Agent, None);
        var now = await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(Kind: "x-y"), now.Revision, Agent, None));
    }

    [Fact]
    public async Task Retire_SetsValidTo_RemovesFromCards()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("kettle", DirectoryState.Flipped);
        var f = await h.Memory.AddFactAsync(h.Fact("Text.", card: "kettle"), Agent, None);
        await h.Memory.RetireFactAsync(new FactRef(f.Id), "  no longer true ", Agent, None);
        var got = await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        Assert.Equal(h.Time.GetUtcNow(), got.ValidTo);
        Assert.Empty(got.Cards);
        Assert.True(Assert.Single(await h.CardFactsAsync(card)).IsRemoved);
        Assert.Equal("no longer true", await h.TextAsync("SELECT RetireReason FROM mem_Fact"));
        Assert.Equal(1, await h.Db.ScalarAsync("SELECT count(*) FROM mem_Fact"));
    }

    [Fact]
    public async Task Retire_Twice_NoChange()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var f = await h.Memory.AddFactAsync(h.Fact("Text."), Agent, None);
        await h.Memory.RetireFactAsync(new FactRef(f.Id), null, Agent, None);
        var rows = (await h.Db.LogAsync()).Count;
        await h.Memory.RetireFactAsync(new FactRef(f.Id), null, Agent, None);
        Assert.Equal(rows, (await h.Db.LogAsync()).Count);
    }

    [Fact]
    public async Task ShadowCard_WriteRefused_WithHint()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (dir, card) = await h.SeedCardAsync("kettle", DirectoryState.Flipped);
        var f = await h.Memory.AddFactAsync(h.Fact("Text.", card: "kettle"), Agent, None);
        await h.SetDirectoryStateAsync(dir, DirectoryState.Shadow);

        var add = await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.AddFactAsync(h.Fact("More.", card: "kettle"), Agent, None));
        Assert.Contains("edit the card file", add.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch("Changed."), f.Revision, Agent, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.RetireFactAsync(new FactRef(f.Id), null, Agent, None));
        Assert.Null((await h.Memory.GetFactAsync(new FactRef(f.Id), None)).ValidTo);
        await h.Memory.AddFactAsync(h.Fact("Card-less."), Agent, None);
        Assert.Single(await h.CardFactsAsync(card));
    }

    [Fact]
    public async Task ShadowCard_TheHubsOwnMarks_Allowed()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (dir, a) = await h.SeedCardAsync("a", DirectoryState.Flipped);
        var (_, b) = await h.SeedCardAsync("b", DirectoryState.Flipped);
        var keep = await h.Memory.AddFactAsync(h.Fact("Same rule.", card: "a"), Agent, None);
        var drop = await h.Memory.AddFactAsync(h.Fact("same rule", card: "b"), Agent, None);
        await h.SetDirectoryStateAsync(dir, DirectoryState.Shadow);

        await h.Memory.MarkStaleAsync([keep.Id], "x.md changed", ChangeContext.Hub, None);
        Assert.True((await h.Memory.GetFactAsync(new FactRef(keep.Id), None)).IsStale);
        await h.Memory.MarkVerifiedAsync(keep.Id, h.Time.GetUtcNow(), ChangeContext.Hub, None);
        Assert.False((await h.Memory.GetFactAsync(new FactRef(keep.Id), None)).IsStale);
        await h.SetDirectoryStateAsync(dir, DirectoryState.Flipped);
        await h.Memory.MergeFactsAsync(new FactRef(keep.Id), new FactRef(drop.Id), ChangeContext.Owner, None);
        Assert.Equal(keep.Id, Assert.Single(await h.CardFactsAsync(b)).FactId);
        Assert.Equal(keep.Id, Assert.Single(await h.CardFactsAsync(a)).FactId);
    }

    [Fact]
    public async Task StaleRevision_Conflict()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var f = await h.Memory.AddFactAsync(h.Fact("Text."), Agent, None);
        await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(Kind: "one-kind"), f.Revision, Agent, None);
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(Kind: "two-kind"), f.Revision, Agent, None));
    }

    [Fact]
    public async Task MarkStale_ThenVerified()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var f = await h.Memory.AddFactAsync(h.Fact("Text."), Agent, None);
        await h.Memory.MarkStaleAsync([f.Id], "src/a.cs changed", ChangeContext.Hub, None);
        await h.Memory.MarkStaleAsync([f.Id], "src/b.cs changed", ChangeContext.Hub, None);
        var stale = await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        Assert.Equal((true, "src/a.cs changed\nsrc/b.cs changed"),
            (stale.IsStale, stale.StaleReason));
        Assert.Single((await h.Memory.ListFactsAsync(new FactQuery(OrgScope.EveryOrganisation, StaleOnly: true), None))
            .Facts);

        var at = h.Time.GetUtcNow().AddMinutes(-1);
        await h.Memory.MarkVerifiedAsync(f.Id, at, ChangeContext.Owner, None);
        var fresh = await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        Assert.Equal((false, null, at), (fresh.IsStale, fresh.StaleReason, fresh.VerifiedAt));
        await Assert.ThrowsAsync<RefusedException>(() => h.Memory.MarkStaleAsync([f.Id], " ", ChangeContext.Hub, None));
    }

    [Fact]
    public async Task MarkStale_RetiredFact_NotMarked()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var f = await h.Memory.AddFactAsync(h.Fact("Text."), Agent, None);
        await h.Memory.RetireFactAsync(new FactRef(f.Id), null, Agent, None);
        await h.Memory.MarkStaleAsync([f.Id], "gone", ChangeContext.Hub, None);
        Assert.False((await h.Memory.GetFactAsync(new FactRef(f.Id), None)).IsStale);
    }

    [Fact]
    public async Task WorkTerm_OnAdd_MakesFactWorkClass()
    {
        await using var h = await MemoryTestHost.CreateAsync(new Dictionary<string, string> { ["Contoso"] = "Acme" });
        var hit = await h.Memory.AddFactAsync(h.Fact("The contoso VPN drops at night."), Agent, None);
        var miss = await h.Memory.AddFactAsync(h.Fact("Contosolike is not the term."), Agent, None);
        Assert.Equal((h.Work, h.Personal), (hit.OrgId, miss.OrgId));
        var updated = await h.Memory.UpdateFactAsync(new FactRef(miss.Id), new FactPatch(Why: "seen at Contoso."),
            miss.Revision, Agent, None);
        Assert.Equal(h.Work, updated.OrgId);
    }

    [Fact]
    public async Task Merge_NotOwner_Refused()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var a = await h.Memory.AddFactAsync(h.Fact("A."), Agent, None);
        var b = await h.Memory.AddFactAsync(h.Fact("B."), Agent, None);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.MergeFactsAsync(new FactRef(a.Id), new FactRef(b.Id), Agent, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.MergeFactsAsync(new FactRef(a.Id), new FactRef(a.Id), ChangeContext.Owner, None));
    }

    [Fact]
    public async Task Merge_AcrossOrgs_Refused()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var a = await h.Memory.AddFactAsync(h.Fact("Same."), Agent, None);
        var b = await h.Memory.AddFactAsync(h.Fact("Same.", h.Work), Agent, None);
        var ex = await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.MergeFactsAsync(new FactRef(a.Id), new FactRef(b.Id), ChangeContext.Owner, None));
        Assert.Contains("two organisations", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Merge_KeepsEachCardsWording()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, a) = await h.SeedCardAsync("a", DirectoryState.Flipped);
        var (_, b) = await h.SeedCardAsync("b", DirectoryState.Flipped);
        var keep = await h.Memory.AddFactAsync(h.Fact("Never amend a pushed commit.", card: "a", why: "history."),
            Agent, None);
        var drop = await h.Memory.AddFactAsync(h.Fact("never amend a pushed commit", card: "b", why: "History"), Agent,
            None);

        await h.Memory.MergeFactsAsync(new FactRef(keep.Id), new FactRef(drop.Id), ChangeContext.Owner, None);

        var inB = Assert.Single(await h.CardFactsAsync(b));
        Assert.Equal((keep.Id, "never amend a pushed commit", "History", (string?)null),
            (inB.FactId, inB.TextVariant, inB.WhyVariant, inB.HowVariant));
        Assert.Null(Assert.Single(await h.CardFactsAsync(a)).TextVariant);
        var dropped = await h.Memory.GetFactAsync(new FactRef(drop.Id), None);
        Assert.NotNull(dropped.ValidTo);
        Assert.Equal(keep.Id,
            await h.Db.ScalarAsync("SELECT MergedIntoId FROM mem_Fact WHERE Id = $id", ("$id", drop.Id)));
        Assert.Equal(["/mem/Flipped/a.md", "/mem/Flipped/b.md"],
            (await h.Memory.GetFactAsync(new FactRef(keep.Id), None)).Cards);

        var now = await h.Memory.GetFactAsync(new FactRef(keep.Id), None);
        var next = await h.Memory.UpdateFactAsync(new FactRef(keep.Id), new FactPatch("Never rewrite pushed history."),
            now.Revision, ChangeContext.Owner, None);
        var after = Assert.Single(await h.CardFactsAsync(b));
        Assert.Equal((next.Id, (string?)null, "History"), (after.FactId, after.TextVariant, after.WhyVariant));
    }

    [Fact]
    public async Task Search_LiteralTerms_BestFirst()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var weak = await h.Memory.AddFactAsync(
            h.Fact("The kettle is on the third floor, next to a long list of other things in the room."), Agent, None);
        var strong = await h.Memory.AddFactAsync(
            h.Fact("Kettle descaling: citric acid, kettle only.", why: "vinegar swells the kettle seal."), Agent, None);
        await h.Memory.AddFactAsync(h.Fact("Nothing about it."), Agent, None);
        var hits = await h.Memory.SearchFactsAsync("kettle", OrgScope.PersonalOnly, 10, None);
        Assert.Equal([strong.Id, weak.Id], hits.Select(x => x.Id));
        Assert.Contains("[", hits[0].Snippet, StringComparison.Ordinal);
        Assert.Empty(await h.Memory.SearchFactsAsync("\"kettle OR nothing\" NEAR(", OrgScope.PersonalOnly, 10,
            None));
        Assert.Empty(await h.Memory.SearchFactsAsync("kettle missing", OrgScope.PersonalOnly, 10,
            None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.SearchFactsAsync("kettle", OrgScope.PersonalOnly, 51, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.SearchFactsAsync(" ", OrgScope.PersonalOnly, 5, None));
    }

    [Fact]
    public async Task Search_ProjectScope()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var p1 = await h.Ubt.CreateProjectAsync(h.Personal, "AA", "One", ChangeContext.Owner, None);
        var p2 = await h.Ubt.CreateProjectAsync(h.Personal, "BB", "Two", ChangeContext.Owner, None);
        var own = await h.Memory.AddFactAsync(h.Fact("lamp one") with { ProjectId = p1.Id }, Agent, None);
        var other = await h.Memory.AddFactAsync(h.Fact("lamp two") with { ProjectId = p2.Id }, Agent, None);
        var global = await h.Memory.AddFactAsync(h.Fact("lamp everywhere"), Agent, None);
        var hits = (await h.Memory.SearchFactsAsync("lamp", OrgScope.Project(p1.Id), 10, None)).Select(x => x.Id)
            .Order();
        Assert.Equal([own.Id, global.Id], hits);
        Assert.Equal(3, (await h.Memory.SearchFactsAsync("lamp", OrgScope.PersonalOnly, 10, None)).Count);
        Assert.DoesNotContain(other.Id, hits);
    }

    [Fact]
    public async Task List_PagesByIdAndFilters()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var ids = new List<long>();
        for (var i = 0; i < 5; i++)
            ids.Add((await h.Memory.AddFactAsync(h.Fact($"Fact {i}."), Agent, None)).Id);
        await h.Memory.RetireFactAsync(new FactRef(ids[4]), null, Agent, None);
        var page = await h.Memory.ListFactsAsync(new FactQuery(OrgScope.EveryOrganisation, Limit: 2), None);
        Assert.Equal(ids[..2], page.Facts.Select(f => f.Id));
        Assert.Equal(2, page.Remaining);
        var next = await h.Memory.ListFactsAsync(new FactQuery(OrgScope.EveryOrganisation, Limit: 2, AfterId: ids[1]),
            None);
        Assert.Equal(ids[2..4], next.Facts.Select(f => f.Id));
        Assert.Equal(0, next.Remaining);
        Assert.Equal(5,
            (await h.Memory.ListFactsAsync(new FactQuery(OrgScope.EveryOrganisation, IncludeRetired: true), None)).Facts
            .Count);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.ListFactsAsync(new FactQuery(OrgScope.EveryOrganisation, Limit: 0), None));
    }

    [Fact]
    public async Task Check_RegisteredAndValid_Accepted_ElseRefused()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: new OneCheck());
        var f = await h.Memory.AddFactAsync(h.Fact("x") with { CheckId = "file-exists", CheckArgs = "{}" }, Agent,
            None);
        Assert.Equal("file-exists", f.CheckId);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.AddFactAsync(h.Fact("x") with { CheckId = "file-exists", CheckArgs = "bad" }, Agent, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.AddFactAsync(h.Fact("x") with { CheckId = "rm -rf" }, Agent, None));
    }

    private sealed class OneCheck : ICheckRegistry, ICheck
    {
        public string Id => "file-exists";

        public string? Validate(string? argsJson)
        {
            return argsJson == "bad" ? "path is required" : null;
        }

        public Task<CheckOutcome> RunAsync(string? argsJson, CancellationToken ct)
        {
            return Task.FromResult(new CheckOutcome(true, ""));
        }

        public IReadOnlyList<string> Ids => [Id];

        public ICheck? Find(string id)
        {
            return id == Id ? this : null;
        }
    }
}