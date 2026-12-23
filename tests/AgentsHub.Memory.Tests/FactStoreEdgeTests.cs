using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Persistence;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.Memory.Tests;

public class FactStoreEdgeTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ChangeContext Agent = new("s-1", null, null, "claude", null);

    [Fact]
    public async Task Search_ProjectScope_KeepsToTheProjectsOrganisation()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var mine = await h.Ubt.CreateProjectAsync(h.Personal, "AA", "Mine", ChangeContext.Owner, None);
        var work = await h.Ubt.CreateProjectAsync(h.Work, "WW", "Work", ChangeContext.Owner, None);
        var workWide = await h.Memory.AddFactAsync(h.Fact("vpn rotates mondays", h.Work), Agent, None);
        var personalWide = await h.Memory.AddFactAsync(h.Fact("vpn at home is off"), Agent, None);
        var seenHere = await h.SeedProjectCardAsync("seen", h.Work, mine.Id);
        var workDir = await h.SeedProjectCardAsync("workwide", h.Work, null);
        var elsewhere = await h.SeedProjectCardAsync("elsewhere", h.Personal, work.Id);
        var a = await h.Memory.AddFactAsync(h.Fact("vpn card seen here", h.Work), Agent, None);
        var b = await h.Memory.AddFactAsync(h.Fact("vpn card of work", h.Work), Agent, None);
        var c = await h.Memory.AddFactAsync(h.Fact("vpn card elsewhere"), Agent, None);
        await h.ShowInCardAsync(seenHere, a.Id);
        await h.ShowInCardAsync(workDir, b.Id);
        await h.ShowInCardAsync(elsewhere, c.Id);

        var forMine = (await h.Memory.SearchFactsAsync("vpn", OrgScope.Project(mine.Id), 50, None)).Select(x => x.Id)
            .Order().ToList();
        Assert.Equal([personalWide.Id, a.Id], forMine);
        var forWork = (await h.Memory.SearchFactsAsync("vpn", OrgScope.Project(work.Id), 50, None)).Select(x => x.Id)
            .Order().ToList();
        Assert.Equal([workWide.Id, b.Id, c.Id], forWork);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Memory.SearchFactsAsync("vpn", OrgScope.Project(999), 5, None));

        long[] every = [workWide.Id, personalWide.Id, a.Id, b.Id, c.Id];
        Assert.Equal(forMine,
            (await h.Memory.FactsInScopeAsync(every, OrgScope.Project(mine.Id), None)).Select(x => x.Id));
        Assert.Equal(forWork,
            (await h.Memory.FactsInScopeAsync(every, OrgScope.Project(work.Id), None)).Select(x => x.Id));
        Assert.Equal([personalWide.Id, c.Id],
            (await h.Memory.FactsInScopeAsync(every, OrgScope.PersonalOnly, None)).Select(x => x.Id));
        Assert.Equal([workWide.Id, a.Id, b.Id],
            (await h.Memory.FactsInScopeAsync(every, OrgScope.Organisation(h.Work), None)).Select(x => x.Id));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Memory.FactsInScopeAsync(every, OrgScope.Project(999), None));
    }

    [Fact]
    public async Task Search_NoProject_PersonalOnly_WorkInItsProjectOrNamedOrganisation()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var work = await h.Ubt.CreateProjectAsync(h.Work, "WW", "Work", ChangeContext.Owner, None);
        var mine = await h.Ubt.CreateProjectAsync(h.Personal, "AA", "Mine", ChangeContext.Owner, None);
        var workFact = await h.Memory.AddFactAsync(h.Fact("fuse box rule", h.Work), Agent, None);
        var personalFact = await h.Memory.AddFactAsync(h.Fact("fuse box at home"), Agent, None);
        long[] both = [workFact.Id, personalFact.Id];

        async Task<string> SeenAsync(OrgScope scope)
        {
            return string.Join(',',
                    (await h.Memory.SearchFactsAsync("fuse", scope, 50, None)).Select(x => x.Id).Order()) + "|"
                + string.Join(',', (await h.Memory.FactsInScopeAsync(both, scope, None)).Select(x => x.Id));
        }

        var (onlyWork, onlyPersonal) = ($"{workFact.Id}|{workFact.Id}", $"{personalFact.Id}|{personalFact.Id}");

        Assert.Equal(onlyPersonal, await SeenAsync(OrgScope.PersonalOnly));
        Assert.Equal(await SeenAsync(OrgScope.PersonalOnly), await SeenAsync(OrgScope.ForProject(null)));
        var page = await h.Memory.SearchFactsPageAsync("fuse", OrgScope.PersonalOnly, 1, None);
        Assert.Equal((1, 0), (page.Hits.Count, page.Remaining));
        Assert.Equal(onlyWork, await SeenAsync(OrgScope.Project(work.Id)));
        Assert.Equal(onlyWork, await SeenAsync(OrgScope.Organisation(h.Work)));
        Assert.Equal(onlyPersonal, await SeenAsync(OrgScope.Project(mine.Id)));
        Assert.Equal(onlyPersonal, await SeenAsync(OrgScope.Organisation(h.Personal)));
        var ofProject =
            await h.Memory.AddFactAsync(h.Fact("fuse spares", h.Work) with { ProjectId = work.Id }, Agent, None);
        Assert.Equal([workFact.Id, ofProject.Id],
            (await h.Memory.SearchFactsAsync("fuse", OrgScope.Organisation(h.Work), 50, None)).Select(x => x.Id)
            .Order());
        Assert.DoesNotContain(ofProject.Id,
            (await h.Memory.SearchFactsAsync("fuse", OrgScope.PersonalOnly, 50, None)).Select(x => x.Id));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Memory.SearchFactsAsync("fuse", OrgScope.Organisation(999), 5, None));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Memory.FactsInScopeAsync(both, OrgScope.Organisation(999), None));
    }

    [Fact]
    public async Task FactsInScope_LiveKnownOnly_TextAndStale()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var live = await h.Memory.AddFactAsync(h.Fact("kettle descaled monthly"), Agent, None);
        var gone = await h.Memory.AddFactAsync(h.Fact("kettle is red"), Agent, None);
        await h.Memory.RetireFactAsync(new FactRef(gone.Id), "repainted", Agent, None);
        await h.Memory.MarkStaleAsync([live.Id], "the cited file changed", Agent, None);
        var hit = Assert.Single(await h.Memory.FactsInScopeAsync([gone.Id, live.Id, live.Id, 999],
            OrgScope.PersonalOnly, None));
        Assert.Equal((live.Id, live.DisplayId, "kettle descaled monthly", "kettle descaled monthly", 0.0, true),
            (hit.Id, hit.DisplayId, hit.Text, hit.Snippet, hit.Rank, hit.IsStale));
        Assert.Empty(await h.Memory.FactsInScopeAsync([], OrgScope.PersonalOnly, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.FactsInScopeAsync([.. Enumerable.Range(1, 51).Select(i => (long)i)], OrgScope.PersonalOnly, None));
        Assert.Equal("kettle descaled monthly",
            Assert.Single(await h.Memory.SearchFactsAsync("descaled", OrgScope.PersonalOnly, 5, None)).Text);
    }

    [Fact]
    public async Task Supersede_WithAWorkTerm_InACardOnlyPersonalDirectoriesShow_Refused_NothingMovesToWork()
    {
        // the hub never writes work text into a file only personal directories show, so it does not take it into such a card either
        await using var h = await MemoryTestHost.CreateAsync(new Dictionary<string, string> { ["Contoso"] = "Acme" });
        var (_, card) = await h.SeedCardAsync("notes", DirectoryState.Flipped);
        var f = await h.Memory.AddFactAsync(h.Fact("The VPN drops.", card: "notes"), Agent, None);
        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch("The Contoso VPN drops."), f.Revision, Agent,
                None));
        Assert.Contains("would put work-class text into", refused.Message, StringComparison.Ordinal);
        Assert.Contains("only personal directories show", refused.Message, StringComparison.Ordinal);
        Assert.Equal(h.Personal, Assert.Single(await h.CardFactsAsync(card)).OrgId);
        Assert.Equal(h.Personal, await h.Db.ScalarAsync("SELECT OrgId FROM mem_Card WHERE Id = $id", ("$id", card)));
        Assert.Null((await h.Memory.GetFactAsync(new FactRef(f.Id), None)).ValidTo);
    }

    [Fact]
    public async Task Retire_InAWorkClassedCardOnlyPersonalDirectoriesShow_Refused_TheFactStays()
    {
        // a retire in a card the generator never writes would never reach the file: refused at retire time, as add and update are
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("notes", DirectoryState.Flipped);
        var f = await h.Memory.AddFactAsync(h.Fact("The VPN drops.", card: "notes"), Agent, None);
        var control = await h.Memory.AddFactAsync(h.Fact("The router reboots.", card: "notes"), Agent, None);
        await h.Memory.RetireFactAsync(new FactRef(control.Id), "gone", Agent, None);
        await h.Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            db.Cards.Single(c => c.Id == card).OrgId = h.Work;
            await db.SaveChangesAsync(ct);
            return 0;
        }, None);

        var refused =
            await Assert.ThrowsAsync<RefusedException>(() =>
                h.Memory.RetireFactAsync(new FactRef(f.Id), "gone", Agent, None));

        Assert.Contains("only personal directories show", refused.Message, StringComparison.Ordinal);
        Assert.Contains("edit the card file", refused.Message, StringComparison.Ordinal);
        Assert.Null((await h.Memory.GetFactAsync(new FactRef(f.Id), None)).ValidTo);
        Assert.False((await h.CardFactsAsync(card)).Single(x => x.FactId == f.Id).IsRemoved);
        Assert.NotNull((await h.Memory.GetFactAsync(new FactRef(control.Id), None)).ValidTo);
    }

    [Fact]
    public async Task Merge_InAWorkClassedCardOnlyPersonalDirectoriesShow_Refused_BothFactsStay()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("notes", DirectoryState.Flipped);
        var keep = await h.Memory.AddFactAsync(h.Fact("The VPN drops.", card: "notes"), Agent, None);
        var drop = await h.Memory.AddFactAsync(h.Fact("The VPN drops at night.", card: "notes"), Agent, None);
        var controlKeep = await h.Memory.AddFactAsync(h.Fact("The router reboots.", card: "notes"), Agent, None);
        var controlDrop = await h.Memory.AddFactAsync(h.Fact("The router reboots daily.", card: "notes"), Agent, None);
        await h.Memory.MergeFactsAsync(new FactRef(controlKeep.Id), new FactRef(controlDrop.Id), ChangeContext.Owner,
            None);
        await h.Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            db.Cards.Single(c => c.Id == card).OrgId = h.Work;
            await db.SaveChangesAsync(ct);
            return 0;
        }, None);

        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.MergeFactsAsync(new FactRef(keep.Id), new FactRef(drop.Id), ChangeContext.Owner, None));

        Assert.Contains("only personal directories show", refused.Message, StringComparison.Ordinal);
        Assert.Contains($"merging {new FactRef(drop.Id)} into {new FactRef(keep.Id)}", refused.Message,
            StringComparison.Ordinal);
        Assert.Null((await h.Memory.GetFactAsync(new FactRef(drop.Id), None)).ValidTo);
        Assert.Contains(await h.CardFactsAsync(card), x => x.FactId == drop.Id && !x.IsRemoved);
        Assert.NotNull((await h.Memory.GetFactAsync(new FactRef(controlDrop.Id), None)).ValidTo);
    }

    [Fact]
    public async Task Add_PersonalFactOnAWorkProject_IsWork()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var project = await h.Ubt.CreateProjectAsync(h.Work, "WW", "Work", ChangeContext.Owner, None);
        var f = await h.Memory.AddFactAsync(h.Fact("About the work project.") with { ProjectId = project.Id }, Agent,
            None);
        Assert.Equal(h.Work, f.OrgId);
    }

    [Fact]
    public async Task Merge_TwoTypes_TwoProjects_OrARetiredFact_Refused()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var p = await h.Ubt.CreateProjectAsync(h.Personal, "AA", "A", ChangeContext.Owner, None);
        var user = await h.Memory.AddFactAsync(h.Fact("Same.") with { Type = FactType.User }, Agent, None);
        var feedback = await h.Memory.AddFactAsync(h.Fact("Same."), Agent, None);
        var scoped = await h.Memory.AddFactAsync(h.Fact("Same.") with { ProjectId = p.Id }, Agent, None);
        var retired = await h.Memory.AddFactAsync(h.Fact("Same."), Agent, None);
        await h.Memory.RetireFactAsync(new FactRef(retired.Id), null, Agent, None);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.MergeFactsAsync(new FactRef(user.Id), new FactRef(feedback.Id), ChangeContext.Owner, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.MergeFactsAsync(new FactRef(feedback.Id), new FactRef(scoped.Id), ChangeContext.Owner, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.MergeFactsAsync(new FactRef(feedback.Id), new FactRef(retired.Id), ChangeContext.Owner, None));
    }

    [Fact]
    public async Task Merge_BothInOneCard_TheCardShowsTheKeptFactTwice_ItsBytesUnchanged()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("dup", DirectoryState.Flipped);
        var keep = await h.Memory.AddFactAsync(h.Fact("Keep it.", card: "dup", why: "because."), Agent, None);
        var drop = await h.Memory.AddFactAsync(h.Fact("keep it", card: "dup"), Agent, None);
        await h.Memory.MergeFactsAsync(new FactRef(keep.Id), new FactRef(drop.Id), ChangeContext.Owner, None);
        var rows = (await h.CardFactsAsync(card)).OrderBy(x => x.Ordinal).ToList();
        Assert.Equal([keep.Id, keep.Id], rows.Select(x => x.FactId));
        Assert.Equal([null, "keep it"], rows.Select(x => x.TextVariant));
        Assert.Null(rows[1].WhyVariant);
        var dropped = await h.Memory.GetFactAsync(new FactRef(drop.Id), None);
        Assert.Equal((keep.Id, $"merged into F-{keep.Id}"), (dropped.MergedIntoId, dropped.RetireReason));
    }

    [Fact]
    public async Task Update_CheckArgsOrCheckAlone_ValidatedWithWhatWillRun()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: new OneCheck());
        var f = await h.Memory.AddFactAsync(h.Fact("x") with { CheckId = "file-exists", CheckArgs = "{}" }, Agent,
            None);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(CheckArgs: "garbage"), f.Revision, Agent, None));
        var plain = await h.Memory.AddFactAsync(h.Fact("y"), Agent, None);
        await Assert.ThrowsAsync<RefusedException>(() => h.Memory.UpdateFactAsync(new FactRef(plain.Id),
            new FactPatch(CheckId: "file-exists"), plain.Revision, Agent, None));
        var cleared =
            await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(CheckId: ""), f.Revision, Agent, None);
        Assert.Null(cleared.CheckId);
    }

    [Theory]
    [InlineData("two\nlines")]
    [InlineData("carriage\rreturn")]
    public async Task WhyOrHow_OnOneLineOnly(string value)
    {
        await using var h = await MemoryTestHost.CreateAsync();
        await Assert.ThrowsAsync<RefusedException>(() => h.Memory.AddFactAsync(h.Fact("x", why: value), Agent, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.AddFactAsync(h.Fact("x") with { HowToApply = value }, Agent, None));
        var f = await h.Memory.AddFactAsync(h.Fact("x"), Agent, None);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(Why: value), f.Revision, Agent, None));
    }

    [Fact]
    public async Task EmptyWhy_IsNone_AndAnEmptyPatchClearsIt()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        Assert.Null((await h.Memory.AddFactAsync(h.Fact("x", why: ""), Agent, None)).Why);
        var f = await h.Memory.AddFactAsync(h.Fact("y", why: "because"), Agent, None);
        var next = await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(Why: ""), f.Revision, Agent, None);
        Assert.Null(next.Why);
        Assert.Equal(f.Id, next.SupersedesId);
    }

    [Fact]
    public async Task Ordinals_NeverReused()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("c", DirectoryState.Flipped);
        await h.Memory.AddFactAsync(h.Fact("one", card: "c"), Agent, None);
        var two = await h.Memory.AddFactAsync(h.Fact("two", card: "c"), Agent, None);
        await h.Memory.RetireFactAsync(new FactRef(two.Id), null, Agent, None);
        var three = await h.Memory.AddFactAsync(h.Fact("three", card: "c"), Agent, None);
        Assert.Equal(2, (await h.CardFactsAsync(card)).Single(x => x.FactId == three.Id).Ordinal);
    }

    [Fact]
    public async Task Add_ToAnArchivedCard_Refused()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("old", DirectoryState.Flipped);
        await h.ExecAsync($"UPDATE mem_Card SET IsArchived = 1 WHERE Id = {card}");
        await Assert.ThrowsAsync<RefusedException>(() => h.Memory.AddFactAsync(h.Fact("x", card: "old"), Agent, None));
    }

    [Fact]
    public async Task Update_NothingChanged_WritesNothing()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var f = await h.Memory.AddFactAsync(h.Fact("x"), Agent, None);
        var rows = (await h.Db.LogAsync()).Count;
        var same = await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch("x"), f.Revision, Agent, None);
        Assert.Equal((f.Id, f.Revision), (same.Id, same.Revision));
        Assert.Equal(rows, (await h.Db.LogAsync()).Count);
    }

    [Fact]
    public async Task MarkStale_OfASupersededOrMergedId_MarksTheLiveSuccessor()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var f = await h.Memory.AddFactAsync(h.Fact("Old."), Agent, None);
        var next = await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch("New."), f.Revision, Agent, None);
        var other = await h.Memory.AddFactAsync(h.Fact("new"), Agent, None);
        await h.Memory.MergeFactsAsync(new FactRef(next.Id), new FactRef(other.Id), ChangeContext.Owner, None);
        await h.Memory.MarkStaleAsync([other.Id, 999], "a.cs changed", ChangeContext.Hub, None);
        Assert.True((await h.Memory.GetFactAsync(new FactRef(next.Id), None)).IsStale);
        await h.Memory.MarkVerifiedAsync(next.Id, h.Time.GetUtcNow(), ChangeContext.Hub, None);
        await h.Memory.MarkStaleAsync([f.Id], "b.cs changed", ChangeContext.Hub, None);
        Assert.Equal("b.cs changed", (await h.Memory.GetFactAsync(new FactRef(next.Id), None)).StaleReason);
    }

    [Fact]
    public async Task ShadowThroughAnyDirectory_Refuses_EvenWhenAnotherIsFlipped()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("both", DirectoryState.Flipped);
        var f = await h.Memory.AddFactAsync(h.Fact("x", card: "both"), Agent, None);
        await h.AddVisibilityAsync(card, DirectoryState.Shadow);
        var ex = await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.RetireFactAsync(new FactRef(f.Id), null, Agent, None));
        Assert.Contains("edit the card file", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Add_WithAnIdempotencyKey_WritesOnce()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var ctx = Agent with { IdempotencyKey = "k-1" };
        var a = await h.Memory.AddFactAsync(h.Fact("once"), ctx, None);
        var b = await h.Memory.AddFactAsync(h.Fact("once"), ctx, None);
        Assert.Equal(a.Id, b.Id);
        Assert.Equal(1, await h.Db.ScalarAsync("SELECT count(*) FROM mem_Fact"));
    }

    [Fact]
    public async Task ChangesForProject_CardVisibleFact_RetiredStillShown_Limits()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var mine = await h.Ubt.CreateProjectAsync(h.Personal, "AA", "Mine", ChangeContext.Owner, None);
        var card = await h.SeedProjectCardAsync("seen", h.Work, mine.Id);
        var seen = await h.Memory.AddFactAsync(h.Fact("vpn card seen here", h.Work), Agent, None);
        await h.ShowInCardAsync(card, seen.Id);
        var hidden = await h.Memory.AddFactAsync(h.Fact("vpn of work only", h.Work), Agent, None);
        await h.Memory.RetireFactAsync(new FactRef(seen.Id), "rotated", Agent, None);
        var changes = await h.Memory.ChangesForProjectAsync(mine.Id, 0, 10, None);
        var change =
            Assert.Single(
                changes);
        Assert.Equal((seen.DisplayId, "fact retired", "s:s-1"), (change.DisplayId, change.What, change.By));
        Assert.Equal(change.Seq, await h.Memory.NewestFactSeqAsync(mine.Id, 0, None));
        Assert.Equal(0, await h.Memory.NewestFactSeqAsync(mine.Id, change.Seq, None));
        Assert.Empty(await h.Memory.ChangesForProjectAsync(mine.Id, change.Seq, 10, None));
        Assert.DoesNotContain(changes, c => c.DisplayId == hidden.DisplayId);
        await Assert.ThrowsAsync<RefusedException>(() => h.Memory.ChangesForProjectAsync(mine.Id, 0, 0, None));
        await Assert.ThrowsAsync<NotFoundException>(() => h.Memory.ChangesForProjectAsync(999, 0, 5, None));
    }

    [Fact]
    public async Task ChangesForProject_MergedFact_ScopedThroughTheKeptFact()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var mine = await h.Ubt.CreateProjectAsync(h.Personal, "AA", "Mine", ChangeContext.Owner, None);
        var other = await h.Ubt.CreateProjectAsync(h.Personal, "BB", "Other", ChangeContext.Owner, None);
        var card = await h.SeedProjectCardAsync("seen", h.Personal, mine.Id);
        var keep = await h.Memory.AddFactAsync(h.Fact("bins go out tuesday"), Agent, None);
        var drop = await h.Memory.AddFactAsync(h.Fact("tuesday the bins go out"), Agent, None);
        await h.ShowInCardAsync(card, keep.Id);
        await h.ShowInCardAsync(card, drop.Id);
        var mark = await h.Memory.NewestFactSeqAsync(mine.Id, 0, None);
        await h.Memory.MergeFactsAsync(new FactRef(keep.Id), new FactRef(drop.Id), ChangeContext.Owner, None);
        Assert.Contains(await h.Memory.ChangesForProjectAsync(mine.Id, mark, 10, None),
            c => c.DisplayId == drop.DisplayId && c.What == "fact retired");
        Assert.DoesNotContain(await h.Memory.ChangesForProjectAsync(other.Id, mark, 10, None),
            c => c.DisplayId == drop.DisplayId);
    }

    [Fact]
    public async Task AddFact_OfAWorkProject_NamedForAnotherWorkOrg_TakesTheProjectsOrg()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var globex = await h.Ubt.CreateOrgAsync("Globex", DataClass.Work, ChangeContext.Owner, None);
        var work = await h.Ubt.CreateProjectAsync(h.Work, "WW", "Work", ChangeContext.Owner, None);

        var fact = await h.Memory.AddFactAsync(
            new NewFact(globex, work.Id, FactType.Project, "the release train leaves on fridays"), Agent, None);

        Assert.Equal(h.Work, fact.OrgId);
    }

    private sealed class OneCheck : ICheckRegistry, ICheck
    {
        public string Id => "file-exists";

        public string? Validate(string? argsJson)
        {
            return argsJson is "{}" ? null : "arguments must be {}";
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