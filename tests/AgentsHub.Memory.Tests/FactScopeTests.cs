using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.Memory.Tests;

public class FactScopeTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ChangeContext Agent = new("s-1", null, null, "claude", null);

    private static async Task<World> SeedAsync(MemoryTestHost h)
    {
        var w = new World(h)
        {
            Mine = (await h.Ubt.CreateProjectAsync(h.Personal, "AA", "Mine", ChangeContext.Owner, None)).Id,
            Work = (await h.Ubt.CreateProjectAsync(h.Work, "WW", "Work", ChangeContext.Owner, None)).Id,
            OtherWork = (await h.Ubt.CreateProjectAsync(h.Work, "XX", "Other work", ChangeContext.Owner, None)).Id
        };

        async Task<long> AddAsync(string text, long org, long? project = null, long? card = null)
        {
            var fact = await h.Memory.AddFactAsync(new NewFact(org, project, FactType.Reference, "zeta " + text), Agent,
                None);
            if (card is { } c)
                await h.ShowInCardAsync(c, fact.Id);
            return fact.Id;
        }

        w.PersonalWide = await AddAsync("personal wide", h.Personal);
        w.WorkWide = await AddAsync("work wide", h.Work);
        w.OfWork = await AddAsync("of the work project", h.Work, w.Work);
        w.OfOtherWork = await AddAsync("of the other work project", h.Work, w.OtherWork);
        w.WorkCardInMine = await AddAsync("work card in my directory", h.Work,
            card: await h.SeedProjectCardAsync("seen", h.Work, w.Mine));
        w.WorkCardWorkWide = await AddAsync("work card work wide", h.Work,
            card: await h.SeedProjectCardAsync("workwide", h.Work, null));
        w.PersonalCardInWork = await AddAsync("personal card in the work directory", h.Personal,
            card: await h.SeedProjectCardAsync("elsewhere", h.Personal, w.Work));
        w.UserCard = await AddAsync("who the owner is", h.Personal,
            card: await h.SeedProjectCardAsync("me", h.Personal, null));
        w.FeedbackCardInMine = await AddAsync("how he wants it done", h.Personal,
            card: await h.SeedProjectCardAsync("style", h.Personal, w.Mine));
        w.ProjectCard = await AddAsync("a personal project note", h.Personal,
            card: await h.SeedProjectCardAsync("garden", h.Personal, null));
        w.WorkRetired = await AddAsync("work retired", h.Work);
        w.PersonalRetired = await AddAsync("personal retired", h.Personal);
        await h.Memory.RetireFactAsync(new FactRef(w.WorkRetired), null, Agent, None);
        await h.Memory.RetireFactAsync(new FactRef(w.PersonalRetired), null, Agent, None);
        await CardAsync(h, "me", c => c.Type = FactType.User);
        await CardAsync(h, "style", c => c.Type = FactType.Feedback);
        await CardAsync(h, "garden", c => c.Type = FactType.Project);
        return w;
    }

    private static Task CardAsync(MemoryTestHost h, string slug, Action<Card> change)
    {
        return h.Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            change(db.Cards.Single(c => c.Slug == slug));
            return await db.SaveChangesAsync(ct);
        }, None);
    }

    private static async Task<List<long>> ListAsync(World w, OrgScope scope, bool retired = false)
    {
        return
        [
            .. (await w.H.Memory.ListFactsAsync(new FactQuery(scope, IncludeRetired: retired, Limit: 200), None)).Facts
            .Select(f => f.Id)
        ];
    }

    private static async Task<Wide> SeedWideAsync(MemoryTestHost h)
    {
        var w = await SeedAsync(h);
        var home = await h.Ubt.CreateOrgAsync("Home", DataClass.Personal, ChangeContext.Owner, None);
        var globex = await h.Ubt.CreateOrgAsync("Globex", DataClass.Work, ChangeContext.Owner, None);
        var homeProject = (await h.Ubt.CreateProjectAsync(home, "HH", "Home", ChangeContext.Owner, None)).Id;
        var globexProject = (await h.Ubt.CreateProjectAsync(globex, "GG", "Globex", ChangeContext.Owner, None)).Id;

        async Task<long> AddAsync(string text, long org, FactType type, long? project = null, params long[] cards)
        {
            var fact = await h.Memory.AddFactAsync(new NewFact(org, project, type, "zeta " + text), Agent, None);
            foreach (var c in cards)
                await h.ShowInCardAsync(c, fact.Id);
            return fact.Id;
        }

        var seen = await h.SeedProjectCardAsync("seen-too", h.Work, w.Mine);
        var removed = await AddAsync("work fact once in my directory", h.Work, FactType.Project, null, seen);
        var ownProject = await AddAsync("of the work project and in a card of mine", h.Work, FactType.Project, w.Work,
            seen);
        var two = await AddAsync("in two cards", h.Personal, FactType.Feedback, null,
            await h.SeedProjectCardAsync("two-a", h.Personal, w.Mine),
            await h.SeedProjectCardAsync("two-b", h.Personal, w.Work));
        var archive = await h.SeedProjectCardAsync("old", h.Personal, w.Mine);
        var archived = await AddAsync("an archived note", h.Personal, FactType.Project, null, archive);
        var homeUser = await h.SeedProjectCardAsync("me-at-home", home, null);
        var retiredInCard = await AddAsync("once in the style card", h.Personal, FactType.Feedback, null,
            await h.SeedProjectCardAsync("style-too", h.Personal, w.Mine));
        var superseded = await AddAsync("an old wording", h.Personal, FactType.User, null,
            await h.SeedProjectCardAsync("me-too", h.Personal, null));
        var wide = new Wide(w, home, globex, homeProject, globexProject, removed, ownProject, two, archived,
            await AddAsync("home wide", home, FactType.Project),
            await AddAsync("who the owner is at home", home, FactType.User, null, homeUser),
            await AddAsync("globex wide", globex, FactType.Reference),
            await AddAsync("of the globex project", globex, FactType.Project, globexProject),
            retiredInCard, superseded,
            (await h.Memory.UpdateFactAsync(new FactRef(superseded), new FactPatch("zeta a new wording"),
                (await h.Memory.GetFactAsync(new FactRef(superseded), None)).Revision, Agent, None)).Id);
        await h.Memory.RetireFactAsync(new FactRef(retiredInCard), null, Agent, None);
        await CardAsync(h, "me-at-home", c => c.Type = FactType.User);
        await CardAsync(h, "me-too", c => c.Type = FactType.User);
        await CardAsync(h, "old", c => c.IsArchived = true);
        await h.Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            db.CardFacts.Single(x => x.FactId == removed).IsRemoved = true;
            db.Facts.Single(f => f.Id == archived).ValidTo =
                s.Now;
            return await db.SaveChangesAsync(ct);
        }, None);
        return wide;
    }

    [Fact]
    public async Task List_NoProject_PersonalOnly_AWorkFactNeedsItsProjectOrItsOrganisation()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var w = await SeedAsync(h);

        Assert.Equal([w.PersonalWide, w.PersonalCardInWork, w.UserCard, w.FeedbackCardInMine, w.ProjectCard],
            await ListAsync(w, OrgScope.PersonalOnly));
        Assert.Equal([w.WorkWide, w.OfWork, w.OfOtherWork, w.WorkCardInMine, w.WorkCardWorkWide],
            await ListAsync(w, OrgScope.Organisation(w.H.Work)));
        Assert.Equal([w.PersonalWide, w.WorkCardInMine, w.UserCard, w.FeedbackCardInMine, w.ProjectCard],
            await ListAsync(w, OrgScope.Project(w.Mine)));
        Assert.Equal(
            [w.PersonalWide, w.PersonalCardInWork, w.UserCard, w.FeedbackCardInMine, w.ProjectCard, w.PersonalRetired],
            await ListAsync(w, OrgScope.PersonalOnly, true));
        Assert.Equal([w.WorkWide, w.OfWork, w.OfOtherWork, w.WorkCardInMine, w.WorkCardWorkWide, w.WorkRetired],
            await ListAsync(w, OrgScope.Organisation(w.H.Work), true));
        Assert.Equal(w.Live, await ListAsync(w, OrgScope.EveryOrganisation));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ListAsync(w, null!));
        await Assert.ThrowsAsync<NotFoundException>(() => ListAsync(w, OrgScope.Project(999)));
        await Assert.ThrowsAsync<NotFoundException>(() => ListAsync(w, OrgScope.Organisation(999)));
    }

    [Fact]
    public async Task WorkProject_SeesThePersonalUserAndFeedbackCards_NoOtherPersonalFact()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var w = await SeedAsync(h);
        long[] expected =
            [w.WorkWide, w.OfWork, w.WorkCardWorkWide, w.PersonalCardInWork, w.UserCard, w.FeedbackCardInMine];
        var scope = OrgScope.Project(w.Work);

        Assert.Equal(expected, await ListAsync(w, scope));
        Assert.Equal(expected, (await w.H.Memory.FactsInScopeAsync(w.Every, scope, None)).Select(f => f.Id));
        Assert.Equal(expected, (await w.H.Memory.SearchFactsAsync("zeta", scope, 50, None)).Select(f => f.Id).Order());
        Assert.Equal([.. expected, w.WorkRetired], await w.H.Memory.VisibleFactsAsync(w.Every, scope, None));

        // a user card that holds a work fact is a work card: its personal facts are no longer the owner's alone to show
        await CardAsync(w.H, "me", c => c.OrgId = w.H.Work);
        Assert.DoesNotContain(w.UserCard, await ListAsync(w, scope));
        Assert.DoesNotContain(w.UserCard, (await w.H.Memory.FactsInScopeAsync(w.Every, scope, None)).Select(f => f.Id));
    }

    [Fact]
    public async Task EveryScope_ListShowAndSearch_SeeTheSameFacts()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var x = await SeedWideAsync(h);
        var w = x.W;
        OrgScope[] scopes =
        [
            OrgScope.PersonalOnly, OrgScope.Organisation(w.H.Personal), OrgScope.Organisation(w.H.Work),
            OrgScope.Organisation(x.Home),
            OrgScope.Organisation(x.Globex), OrgScope.Project(w.Mine), OrgScope.Project(w.Work),
            OrgScope.Project(w.OtherWork), OrgScope.Project(x.HomeProject),
            OrgScope.Project(x.GlobexProject), OrgScope.EveryOrganisation
        ];
        var seen = new Dictionary<OrgScope, List<long>>();
        foreach (var scope in scopes)
        {
            // the SQL rule (search, find, push) over every fact: it must leave retired ones out itself
            var search = (await w.H.Memory.FactsInScopeAsync(x.Every, scope, None)).Select(f => f.Id).ToList();
            Assert.Equal(search, await ListAsync(w, scope));
            Assert.Equal(search, (await w.H.Memory.VisibleFactsAsync(x.Live, scope, None)).ToList());
            Assert.Equal(search,
                (await w.H.Memory.SearchFactsAsync("zeta", scope, 50, None)).Select(f => f.Id).Order().ToList());
            Assert.Equal(await ListAsync(w, scope, true),
                (await w.H.Memory.VisibleFactsAsync(x.Every, scope, None)).ToList());
            Assert.NotEmpty(search);
            seen[scope] = search;
        }

        Assert.Equal(x.Live.Order(), seen[OrgScope.EveryOrganisation]);

        Assert.DoesNotContain(x.RemovedPosition, seen[OrgScope.Project(w.Mine)]);
        Assert.Contains(x.RemovedPosition, seen[OrgScope.Project(w.Work)]);
        Assert.DoesNotContain(x.OwnProjectInCard, seen[OrgScope.Project(w.Mine)]);
        Assert.Contains(x.OwnProjectInCard, seen[OrgScope.Project(w.Work)]);
        Assert.DoesNotContain(x.OwnProjectInCard, seen[OrgScope.Project(w.OtherWork)]);
        Assert.Single(seen[OrgScope.Project(w.Mine)], id => id == x.TwoCards);
        Assert.Single(seen[OrgScope.Project(w.Work)], id => id == x.TwoCards);
        Assert.DoesNotContain(x.TwoCards, seen[OrgScope.Project(x.GlobexProject)]);
        Assert.Contains(x.HomeUserCard, seen[OrgScope.Project(x.GlobexProject)]);
        Assert.DoesNotContain(x.HomeWide, seen[OrgScope.Project(x.GlobexProject)]);
        Assert.DoesNotContain(seen[OrgScope.Project(x.GlobexProject)],
            id => new[] { w.WorkWide, w.OfWork, w.WorkCardWorkWide, x.RemovedPosition }.Contains(id));
        Assert.DoesNotContain(seen[OrgScope.Project(w.Work)], id => id == x.GlobexWide || id == x.OfGlobex);
        Assert.Contains(x.Successor, seen[OrgScope.Project(w.Work)]);
        Assert.DoesNotContain(seen.Values,
            s => s.Contains(x.Superseded) || s.Contains(x.RetiredInCard) || s.Contains(x.Archived));
    }

    [Fact]
    public async Task EveryProject_TheCapsulesChanges_AreOfTheFactsItsListShows()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var x = await SeedWideAsync(h);
        var w = x.W;
        foreach (var project in new[] { w.Mine, w.Work, w.OtherWork, x.HomeProject, x.GlobexProject })
        {
            var changed = (await w.H.Memory.ChangesForProjectAsync(project, 0, 200, None))
                .Select(c => FactRef.Parse(c.DisplayId).Id).ToHashSet();
            Assert.Equal(await ListAsync(w, OrgScope.Project(project)), [.. x.Live.Where(changed.Contains).Order()]);
        }

        var work = (await w.H.Memory.ChangesForProjectAsync(w.Work, 0, 200, None))
            .Select(c => FactRef.Parse(c.DisplayId).Id).ToList();
        Assert.Contains(w.UserCard, work);
        Assert.Contains(w.FeedbackCardInMine, work);
        Assert.DoesNotContain(w.ProjectCard, work);
        Assert.DoesNotContain(w.PersonalWide, work);
    }

    [Fact]
    public async Task WorkProject_MergedPersonalFact_SeenWhereTheKeptFactIs()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var w = await SeedAsync(h);

        async Task<(long Keep, long Drop)> MergedAsync(string slug, FactType type)
        {
            var keep = await h.Memory.AddFactAsync(new NewFact(h.Personal, null, type, $"zeta {slug} kept"), Agent,
                None);
            var drop = await h.Memory.AddFactAsync(new NewFact(h.Personal, null, type, $"zeta {slug} dropped"), Agent,
                None);
            await h.ShowInCardAsync(await h.SeedProjectCardAsync(slug + "-a", h.Personal, null), keep.Id);
            await h.ShowInCardAsync(await h.SeedProjectCardAsync(slug + "-b", h.Personal, null), drop.Id);
            await CardAsync(h, slug + "-a", c => c.Type = type);
            await CardAsync(h, slug + "-b", c => c.Type = type);
            await h.Memory.MergeFactsAsync(new FactRef(keep.Id), new FactRef(drop.Id), ChangeContext.Owner, None);
            return (keep.Id, drop.Id);
        }

        var user = await MergedAsync("who", FactType.User);
        var project = await MergedAsync("plot", FactType.Project);

        var work = (await h.Memory.ChangesForProjectAsync(w.Work, 0, 200, None))
            .Select(c => FactRef.Parse(c.DisplayId).Id).ToList();
        Assert.Contains(user.Keep, work);
        Assert.Contains(user.Drop, work);
        Assert.DoesNotContain(project.Keep, work);
        Assert.DoesNotContain(project.Drop, work);
        var mine = (await h.Memory.ChangesForProjectAsync(w.Mine, 0, 200, None))
            .Select(c => FactRef.Parse(c.DisplayId).Id).ToList();
        Assert.Contains(user.Drop, mine);
        Assert.Contains(project.Drop, mine);
    }

    [Fact]
    public async Task ShadowCard_KindCheck_Refused_WithHint_CardlessAllowed()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (dir, _) = await h.SeedCardAsync("a", DirectoryState.Flipped);
        var keep = await h.Memory.AddFactAsync(h.Fact("Same rule.", card: "a"), Agent, None);
        var loose = await h.Memory.AddFactAsync(h.Fact("Same rule, in no card."), Agent, None);
        var looseTwin = await h.Memory.AddFactAsync(h.Fact("same rule in no card"), Agent, None);
        await h.SetDirectoryStateAsync(dir, DirectoryState.Shadow);
        var rows = (await h.Db.LogAsync()).Count;

        var kind = await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.UpdateFactAsync(new FactRef(keep.Id), new FactPatch(Kind: "rule"), keep.Revision, Agent, None));
        Assert.Contains("edit the card file", kind.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.UpdateFactAsync(new FactRef(keep.Id), new FactPatch(Kind: ""), keep.Revision, Agent, None));
        Assert.Equal(rows, (await h.Db.LogAsync()).Count);

        await h.Memory.UpdateFactAsync(new FactRef(loose.Id), new FactPatch(Kind: "rule"), loose.Revision, Agent, None);
        await h.Memory.MergeFactsAsync(new FactRef(loose.Id), new FactRef(looseTwin.Id), ChangeContext.Owner, None);
        Assert.Equal(loose.Id, (await h.Memory.GetFactAsync(new FactRef(looseTwin.Id), None)).MergedIntoId);
    }

    [Fact]
    public async Task ShadowCard_MarkStaleAndMerge_Allowed()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (dir, cardA) = await h.SeedCardAsync("a", DirectoryState.Flipped);
        var (_, cardB) = await h.SeedCardAsync("b", DirectoryState.Flipped);
        var keep = await h.Memory.AddFactAsync(h.Fact("Same rule.", card: "a"), Agent, None);
        var drop = await h.Memory.AddFactAsync(h.Fact("same rule", card: "b"), Agent, None);
        await h.SetDirectoryStateAsync(dir, DirectoryState.Shadow);

        await h.Memory.MarkStaleAsync([keep.Id], "card a changed", Agent, None);
        Assert.True((await h.Memory.GetFactAsync(new FactRef(keep.Id), None)).IsStale);
        await h.Memory.MarkVerifiedAsync(keep.Id, DateTimeOffset.UnixEpoch, Agent, None);
        Assert.False((await h.Memory.GetFactAsync(new FactRef(keep.Id), None)).IsStale);
        Assert.Contains("only the owner",
            (await Assert.ThrowsAsync<RefusedException>(() =>
                h.Memory.MergeFactsAsync(new FactRef(keep.Id), new FactRef(drop.Id), Agent, None))).Message,
            StringComparison.Ordinal);
        Assert.Null((await h.Memory.GetFactAsync(new FactRef(drop.Id), None)).ValidTo);

        await h.Memory.MergeFactsAsync(new FactRef(keep.Id), new FactRef(drop.Id), ChangeContext.Owner, None);

        var dropped = await h.Memory.GetFactAsync(new FactRef(drop.Id), None);
        Assert.Equal(keep.Id, dropped.MergedIntoId);
        Assert.NotNull(dropped.ValidTo);
        Assert.Null((await h.Memory.GetFactAsync(new FactRef(keep.Id), None)).ValidTo);
        var shown = (await h.CardFactsAsync(cardA)).Concat(await h.CardFactsAsync(cardB)).Where(x => !x.IsRemoved);
        Assert.Equal([(cardA, keep.Id, null), (cardB, keep.Id, "same rule")],
            shown.Select(x => (x.CardId, x.FactId, x.TextVariant)));
    }

    /// <summary>
    ///     Projects AA (personal), WW and XX (Acme) and one fact of every kind the rule tells apart; every text holds
    ///     "zeta".
    /// </summary>
    private sealed class World(MemoryTestHost h)
    {
        public long Mine, Work, OtherWork;

        public long PersonalWide,
            WorkWide,
            OfWork,
            OfOtherWork,
            WorkCardInMine,
            WorkCardWorkWide,
            PersonalCardInWork,
            UserCard,
            FeedbackCardInMine,
            ProjectCard,
            WorkRetired,
            PersonalRetired;

        public MemoryTestHost H { get; } = h;

        public long[] Every =>
        [
            PersonalWide, WorkWide, OfWork, OfOtherWork, WorkCardInMine, WorkCardWorkWide, PersonalCardInWork, UserCard,
            FeedbackCardInMine,
            ProjectCard, WorkRetired, PersonalRetired
        ];

        public long[] Live => [.. Every.Except([WorkRetired, PersonalRetired])];
    }

    private sealed record Wide(
        World W,
        long Home,
        long Globex,
        long HomeProject,
        long GlobexProject,
        long RemovedPosition,
        long OwnProjectInCard,
        long TwoCards,
        long Archived,
        long HomeWide,
        long HomeUserCard,
        long GlobexWide,
        long OfGlobex,
        long RetiredInCard,
        long Superseded,
        long Successor)
    {
        public long[] Every =>
        [
            .. W.Every, RemovedPosition, OwnProjectInCard, TwoCards, Archived, HomeWide, HomeUserCard, GlobexWide,
            OfGlobex, RetiredInCard,
            Superseded, Successor
        ];

        public long[] Live =>
            [.. Every.Except([W.WorkRetired, W.PersonalRetired, Archived, RetiredInCard, Superseded])];
    }
}