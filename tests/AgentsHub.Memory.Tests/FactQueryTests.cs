using AgentsHub.Graph;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Persistence;
using AgentsHub.Memory.Tests.Fixtures;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public sealed class FactQueryTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ChangeContext Agent = new("s-1", null, null, "claude", null);

    private static async Task<World> SeedAsync(MemoryTestHost h)
    {
        var w = new World
        {
            Mine = (await h.Ubt.CreateProjectAsync(h.Personal, "AA", "Mine", ChangeContext.Owner, None)).Id,
            Work = (await h.Ubt.CreateProjectAsync(h.Work, "WW", "Work", ChangeContext.Owner, None)).Id
        };

        async Task<long> AddAsync(string text, long org, long? project = null, long? card = null)
        {
            var fact = await h.Memory.AddFactAsync(new NewFact(org, project, FactType.Reference, "zeta " + text), Agent,
                None);
            if (card is { } c)
                await h.ShowInCardAsync(c, fact.Id);
            return fact.Id;
        }

        w.OwnMine = await AddAsync("of my project", h.Personal, w.Mine);
        w.OwnWork = await AddAsync("of the work project", h.Work, w.Work);
        w.WorkCardInWorkDir = await AddAsync("work card in the work directory", h.Work,
            card: await h.SeedProjectCardAsync("workdir", h.Work, w.Work));
        w.OrgWide = await AddAsync("work wide", h.Work);
        w.OrgDirCard = await AddAsync("work card in the organisation directory", h.Work,
            card: await h.SeedProjectCardAsync("orgdir", h.Work, null));
        w.User = await AddAsync("who the owner is", h.Personal,
            card: await h.SeedProjectCardAsync("me", h.Personal, null));
        w.Feedback = await AddAsync("how he wants it done", h.Personal,
            card: await h.SeedProjectCardAsync("style", h.Personal, w.Mine));
        w.PersonalWide = await AddAsync("personal wide", h.Personal);
        w.PersonalNote = await AddAsync("a personal project note", h.Personal,
            card: await h.SeedProjectCardAsync("garden", h.Personal, null));
        await CardAsync(h, "me", c => c.Type = FactType.User);
        await CardAsync(h, "style", c => c.Type = FactType.Feedback);
        await CardAsync(h, "garden", c => c.Type = FactType.Project);
        return w;
    }

    private static Task CardAsync(MemoryTestHost h, string slug, Action<Card> change)
    {
        return h.Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            change(s.Db<MemoryDbContext>().Cards.Single(c => c.Slug == slug));
            return await s.Db<MemoryDbContext>().SaveChangesAsync(ct);
        }, None);
    }

    private static Task FactAsync(MemoryTestHost h, long id, Action<Fact> change)
    {
        return h.Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            change(s.Db<MemoryDbContext>().Facts.Single(f => f.Id == id));
            return await s.Db<MemoryDbContext>().SaveChangesAsync(ct);
        }, None);
    }

    private static async Task<List<FactRow>> AllAsync(MemoryTestHost h, FactFilter f,
        FactOrder order = FactOrder.StaleFirst, int first = 100)
    {
        var rows = new List<FactRow>();
        FactKey? after = null;
        for (var pages = 0; pages < 100; pages++)
        {
            var slice = await h.Memory.QueryFactsAsync(f, order, after, first, None);
            rows.AddRange(slice.Rows);
            if (!slice.HasMore)
                return rows;
            after = slice.Rows[^1].Key;
        }

        throw new InvalidOperationException("the pages never end");
    }

    private static async Task<int> ListTotalAsync(MemoryTestHost h, OrgScope scope)
    {
        var page = await h.Memory.ListFactsAsync(new FactQuery(scope, Limit: 200), None);
        return page.Facts.Count + page.Remaining;
    }

    /// <summary>
    ///     The stale-first order (group asc, stale desc, updated desc, id desc): negative when <paramref name="a" />
    ///     comes first.
    /// </summary>
    private static int StaleFirst(FactRow a, FactRow b)
    {
        return a.Group.CompareTo(b.Group) is var g and not 0 ? g
            : b.Fact.IsStale.CompareTo(a.Fact.IsStale) is var s and not 0 ? s
            : b.Key.UpdatedAt.CompareTo(a.Key.UpdatedAt) is var u and not 0 ? u
            : b.Fact.Id.CompareTo(a.Fact.Id);
    }

    [Fact]
    public async Task Facts_StaleFirst_KeysetNoDuplicates()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("held", DirectoryState.Flipped);
        var ids = new List<long>();
        for (var i = 0; i < 60; i++)
        {
            // 12 facts in a card, 48 in none; i 20..39 share one instant, so the tie block is longer than a page of 7 and is cut by a page boundary
            ids.Add((await h.Memory.AddFactAsync(h.Fact($"Fact {i}.", card: i < 12 ? "held" : null), Agent, None)).Id);
            if (i is < 20 or > 39)
                h.Time.Advance(TimeSpan.FromSeconds(1));
        }

        await h.Memory.MarkStaleAsync([.. ids.Where((_, i) => i % 6 == 0)], "x changed", ChangeContext.Hub, None);
        foreach (var id in ids.Where((_, i) => i % 6 == 3))
        {
            h.Time.Advance(TimeSpan.FromSeconds(1));
            await h.Memory.MarkStaleAsync([id], "y changed", ChangeContext.Hub, None);
        }

        var rows = await AllAsync(h, new FactFilter(OrgScope.PersonalOnly), first: 25);

        Assert.Equal(60, rows.Count);
        Assert.Equal(60, rows.Select(r => r.Fact.Id).Distinct().Count());
        Assert.Equal(ids.Order(), rows.Select(r => r.Fact.Id).Order());
        Assert.Equal(20, rows.Count(r => r.Fact.IsStale));
        for (var i = 1; i < rows.Count; i++)
            Assert.True(StaleFirst(rows[i - 1], rows[i]) < 0, $"row {i} out of order");
        Assert.Equal([FactGroup.Own, FactGroup.Everywhere], rows.Select(r => r.Group).Distinct());
        Assert.True(rows.Where(r => r.Group == FactGroup.Everywhere)
            .Take(rows.Count(r => r.Group == FactGroup.Everywhere && r.Fact.IsStale)).All(r => r.Fact.IsStale));
        Assert.Equal(rows.Select(r => r.Fact.Id),
            (await AllAsync(h, new FactFilter(OrgScope.PersonalOnly), first: 7)).Select(r => r.Fact.Id));
    }

    [Fact]
    public async Task Counts_EqualListFactsAsync()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var w = await SeedAsync(h);
        await h.Memory.RetireFactAsync(new FactRef(w.OrgWide), null, Agent, None);
        foreach (var scope in new[]
                 {
                     OrgScope.Project(w.Mine), OrgScope.Project(w.Work), OrgScope.PersonalOnly,
                     OrgScope.Organisation(h.Work), OrgScope.Organisation(h.Personal)
                 })
        {
            var counts = await h.Memory.CountFactsAsync(new FactFilter(scope), None);
            Assert.Equal(await ListTotalAsync(h, scope), counts.Total);
            Assert.Equal(counts.Total, (await AllAsync(h, new FactFilter(scope))).Count);
            Assert.True(counts.Total > 0);
        }
    }

    [Fact]
    public async Task Counts_GroupsSumToListTotal()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var w = await SeedAsync(h);
        var counts = await h.Memory.CountFactsAsync(new FactFilter(OrgScope.Project(w.Work)), None);

        Assert.Equal((2, 2, 2, 0), (counts.ByGroup[FactGroup.Own], counts.ByGroup[FactGroup.Organisation],
            counts.ByGroup[FactGroup.Personal],
            counts.ByGroup[FactGroup.Everywhere]));
        Assert.Equal(counts.Total,
            counts.ByGroup[FactGroup.Own] + counts.ByGroup[FactGroup.Organisation] +
            counts.ByGroup[FactGroup.Personal]);
        Assert.Equal(await ListTotalAsync(h, OrgScope.Project(w.Work)), counts.Total);
    }

    [Fact]
    public async Task Groups_OrderedOwnOrganisationPersonalEverywhere()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var w = await SeedAsync(h);

        var work = await AllAsync(h, new FactFilter(OrgScope.Project(w.Work)));
        Assert.Equal([
            G(FactGroup.Own, w.OwnWork, w.WorkCardInWorkDir), G(FactGroup.Organisation, w.OrgWide, w.OrgDirCard),
            G(FactGroup.Personal, w.User, w.Feedback)
        ], Grouped(work));
        var mine = await AllAsync(h, new FactFilter(OrgScope.Project(w.Mine)));
        Assert.Equal([
            G(FactGroup.Own, w.OwnMine, w.Feedback), G(FactGroup.Organisation, w.User, w.PersonalNote),
            G(FactGroup.Everywhere, w.PersonalWide)
        ], Grouped(mine));
        var personal = await AllAsync(h, new FactFilter(OrgScope.PersonalOnly));
        Assert.Equal(
            [G(FactGroup.Own, w.OwnMine, w.User, w.Feedback, w.PersonalNote), G(FactGroup.Everywhere, w.PersonalWide)],
            Grouped(personal));
        Assert.All(await AllAsync(h, new FactFilter(OrgScope.Organisation(h.Work))),
            r => Assert.Equal(FactGroup.Own, r.Group));

        static List<string> Grouped(List<FactRow> rows)
        {
            Assert.Equal(rows.Select(r => r.Group).Order(), rows.Select(r => r.Group));
            return [.. rows.GroupBy(r => r.Group).Select(g => G(g.Key, [.. g.Select(r => r.Fact.Id)]))];
        }

        static string G(FactGroup group, params long[] ids)
        {
            return $"{group}: {string.Join(", ", ids.Order())}";
        }
    }

    [Fact]
    public async Task PersonalUserFeedback_ShownInWorkProject_GroupPersonal()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var w = await SeedAsync(h);
        var rows = await AllAsync(h, new FactFilter(OrgScope.Project(w.Work)));

        Assert.Equal([w.User, w.Feedback],
            rows.Where(r => r.Group == FactGroup.Personal).Select(r => r.Fact.Id).Order());
        Assert.DoesNotContain(rows, r => r.Fact.Id == w.PersonalNote);
        Assert.Equal(["me"], rows.Single(r => r.Fact.Id == w.User).CardSlugs);
    }

    [Fact]
    public async Task PersonalWithoutCard_NotShownInWorkProject()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var w = await SeedAsync(h);
        var feedback = await h.Memory.AddFactAsync(new NewFact(h.Personal, null, FactType.Feedback, "Short answers."),
            Agent, None);

        var rows = await AllAsync(h, new FactFilter(OrgScope.Project(w.Work)));
        var counts = await h.Memory.CountFactsAsync(new FactFilter(OrgScope.Project(w.Work)), None);

        Assert.DoesNotContain(rows, r => r.Fact.Id == feedback.Id || r.Fact.Id == w.PersonalWide);
        Assert.Equal(6, counts.Total);
        Assert.Equal(rows.Count, counts.Total);
    }

    [Fact]
    public async Task IncludePersonalFalse_HidesThemAndCountsDrop()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var w = await SeedAsync(h);
        var off = new FactFilter(OrgScope.Project(w.Work), IncludePersonal: false);

        var rows = await AllAsync(h, off);
        var counts = await h.Memory.CountFactsAsync(off, None);

        Assert.DoesNotContain(rows, r => r.Group == FactGroup.Personal);
        Assert.Equal((4, 4, 0, 2),
            (rows.Count, counts.Total, counts.ByGroup[FactGroup.Personal], counts.PersonalShown));
        Assert.Equal(6, (await h.Memory.CountFactsAsync(off with { IncludePersonal = true }, None)).Total);
    }

    [Fact]
    public async Task CardScope_FileOrder()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, card) = await h.SeedCardAsync("order", DirectoryState.Flipped);
        var f = new List<long>();
        for (var i = 0; i < 5; i++)
            f.Add((await h.Memory.AddFactAsync(h.Fact($"Fact {i}."), Agent, None)).Id);
        foreach (var i in new[] { 3, 1, 4, 0, 2 })
            await h.ShowInCardAsync(card, f[i]);
        await h.Memory.RetireFactAsync(new FactRef(f[4]), null, Agent, None);
        await h.Memory.MarkStaleAsync([f[0]], "x changed", ChangeContext.Hub, None);

        var rows = await AllAsync(h, new FactFilter(OrgScope.PersonalOnly, card), FactOrder.CardOrder, 2);
        Assert.Equal([f[3], f[1], f[0], f[2]], rows.Select(r => r.Fact.Id));
        Assert.Equal([0, 1, 3, 4], rows.Select(r => r.Key.Ordinal));
        Assert.Equal(4, (await h.Memory.CountFactsAsync(new FactFilter(OrgScope.PersonalOnly, card), None)).Total);
        Assert.Contains("needs a card", (await Assert.ThrowsAsync<RefusedException>(() =>
                h.Memory.QueryFactsAsync(new FactFilter(OrgScope.PersonalOnly), FactOrder.CardOrder, null, 10, None)))
            .Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NeedsCheck_OnlyFactsWithACheck()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var now = h.Time.GetUtcNow();

        async Task<long> AddAsync(string text, string? check, Action<Fact>? change = null)
        {
            var id = (await h.Memory.AddFactAsync(h.Fact(text), Agent, None)).Id;
            await FactAsync(h, id, x =>
            {
                x.CheckId = check;
                change?.Invoke(x);
            });
            return id;
        }

        var neverRan = await AddAsync("Never ran.", "file-exists");
        var threeHours = await AddAsync("Checked 3 h ago.", "file-exists", x => x.CheckedAt = now.AddHours(-3));
        var failed = await AddAsync("Failed.", "file-exists",
            x => (x.CheckedAt, x.IsStale, x.StaleReason, x.StaleAt) =
                (now.AddMinutes(-5), true, "check file-exists: gone", now));
        var failedSecond = await AddAsync("Failed after a drift.", "file-exists",
            x => (x.CheckedAt, x.IsStale, x.StaleReason, x.StaleAt) =
                (now.AddMinutes(-5), true, "x changed\ncheck file-exists: gone", now));
        var fresh = await AddAsync("Checked 10 min ago.", "file-exists", x => x.CheckedAt = now.AddMinutes(-10));
        var drifted = await AddAsync("Checked, a cited file drifted.", "file-exists",
            x => (x.CheckedAt, x.IsStale, x.StaleReason, x.StaleAt) = (now.AddMinutes(-10), true, "x changed", now));
        var unverified = await AddAsync("No check, never verified.", null);
        var staleNoCheck = await AddAsync("No check, stale from a cited file.", null,
            x => (x.IsStale, x.StaleReason, x.StaleAt) = (true, "x changed", now));

        var rows = (await AllAsync(h, new FactFilter(OrgScope.PersonalOnly))).ToDictionary(r => r.Fact.Id);

        Assert.Equal([neverRan, threeHours, failed, failedSecond],
            rows.Values.Where(r => r.NeedsCheck).Select(r => r.Fact.Id).Order());
        Assert.False(rows[fresh].NeedsCheck || rows[drifted].NeedsCheck || rows[unverified].NeedsCheck ||
                     rows[staleNoCheck].NeedsCheck);
        var counts = await h.Memory.CountFactsAsync(new FactFilter(OrgScope.PersonalOnly), None);
        Assert.Equal(4, counts.NeedsCheck);
        Assert.Equal(4, (await AllAsync(h, new FactFilter(OrgScope.PersonalOnly, NeedsCheckOnly: true))).Count);
    }

    [Fact]
    public async Task NeedsCheck_FreshImport_CountsZero()
    {
        var tree = Directory.CreateTempSubdirectory("aghub-query-").FullName;
        try
        {
            Copy(Path.Combine(FixtureFiles.Directory, "tree"), tree);
            await using var db = await TempHubDb.CreateAsync(MemoryTestHost.WithGraph, null, MemoryTestHost.Derived);
            var ubt = new UbtService(db.Writer, db.Reader, db.Time);
            var memory = new MemoryService(db.Writer, db.Reader, ubt, WorkTermMatcher.None, null, db.Time);
            var personal = await ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, None);
            var work = await ubt.CreateOrgAsync("Acme", DataClass.Work, ChangeContext.Owner, None);
            await ubt.CreateProjectAsync(personal, "AA", "Home", ChangeContext.Owner, None);
            await ubt.CreateProjectAsync(work, "WW", "Work", ChangeContext.Owner, None);
            var importer = new MemoryImporter(db.Writer, db.Reader, ubt, new GraphService(db.Writer, db.Reader, ubt),
                WorkTermMatcher.None,
                [new TaskIdParser(), new PathParser(), new CommitParser(), new CardLinkParser()]);
            IReadOnlyList<MemoryRoot> roots =
            [
                new(Path.Combine(tree, "personal", "memory"), "Personal", "AA"),
                new(Path.Combine(tree, "work", "memory"), "Acme", "WW")
            ];
            await importer.ImportAsync(new MemoryImportOptions(roots, false) { Configured = roots },
                ChangeContext.Owner, None);

            foreach (var scope in new[] { OrgScope.PersonalOnly, OrgScope.Organisation(work) })
            {
                var counts = await memory.CountFactsAsync(new FactFilter(scope), None);
                Assert.True(counts.Total > 0);
                Assert.Equal(0, counts.NeedsCheck);
            }
        }
        finally
        {
            TempDirs.DeleteTree(tree);
        }

        static void Copy(string from, string to)
        {
            foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
                File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
        }
    }

    [Fact]
    public async Task NeedsCheck_ManualVerify_DoesNotHideAnOverdueCheck()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var id = (await h.Memory.AddFactAsync(h.Fact("Checked long ago."), Agent, None)).Id;
        await FactAsync(h, id, x => x.CheckId = "file-exists");
        await h.Memory.MarkCheckedAsync(id, h.Time.GetUtcNow(), ChangeContext.Hub, None);
        h.Time.Advance(TimeSpan.FromHours(3));
        await h.Memory.MarkVerifiedAsync(id, h.Time.GetUtcNow(), ChangeContext.Owner, None);

        var row = Assert.Single((await h.Memory.QueryFactsAsync(new FactFilter(OrgScope.PersonalOnly),
            FactOrder.StaleFirst, null, 10, None)).Rows);
        Assert.Equal(h.Time.GetUtcNow(), row.Fact.VerifiedAt);
        Assert.True(row.NeedsCheck);
        await h.Memory.MarkCheckedAsync(id, h.Time.GetUtcNow(), ChangeContext.Hub, None);
        Assert.Equal(0, (await h.Memory.CountFactsAsync(new FactFilter(OrgScope.PersonalOnly), None)).NeedsCheck);
    }

    [Fact]
    public async Task MarkChecked_SetsCheckedAt_MarkVerifiedDoesNot()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var a = (await h.Memory.AddFactAsync(h.Fact("A."), Agent, None)).Id;
        var b = (await h.Memory.AddFactAsync(h.Fact("B."), Agent, None)).Id;
        var at = h.Time.GetUtcNow().AddMinutes(-1);

        await h.Memory.MarkCheckedAsync(a, at, ChangeContext.Hub, None);
        await h.Memory.MarkVerifiedAsync(b, at, ChangeContext.Owner, None);

        var checkedAt = await h.Db.Reader.ReadAsync<MemoryDbContext, Dictionary<long, DateTimeOffset?>>(
            async (db, ct) =>
                await db.Facts.Where(f => f.Id == a || f.Id == b).ToDictionaryAsync(f => f.Id, f => f.CheckedAt, ct),
            None);
        Assert.Equal(at, checkedAt[a]);
        Assert.Null(checkedAt[b]);
    }

    [Fact]
    public async Task Migration_AddsCheckedAtAndDismissals_ModelContract()
    {
        Assert.Empty(ModelContract.Violations(ModelContract.ModelOf<MemoryDbContext>(), "mem_"));
        await using var h = await MemoryTestHost.CreateAsync();
        Assert.Equal("1",
            await h.TextAsync(
                "SELECT CAST(count(*) AS TEXT) FROM pragma_table_info('mem_Fact') WHERE name = 'CheckedAt' AND \"notnull\" = 0"));
        Assert.Equal("1", await h.TextAsync(
            "SELECT CAST(count(*) AS TEXT) FROM pragma_index_list('mem_SimilarDismissal') WHERE name = 'IX_mem_SimilarDismissal_FactA_FactB' AND \"unique\" = 1"));
        Assert.Equal("FactA,FactB,OrgId,At,Revision", await h.TextAsync(
            "SELECT group_concat(name) FROM (SELECT name FROM pragma_table_info('mem_SimilarDismissal') WHERE name <> 'Id' ORDER BY cid)"));
    }

    [Fact]
    public async Task FileOwned_ShadowCard_FlippedCardNot()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var (_, shadow) = await h.SeedCardAsync("shadowed");
        var (_, flipped) = await h.SeedCardAsync("flipped", DirectoryState.Flipped);
        var (_, both) = await h.SeedCardAsync("both", DirectoryState.Flipped);
        await h.AddVisibilityAsync(both, DirectoryState.Shadow);

        async Task<long> InAsync(long card, string text)
        {
            var id = (await h.Memory.AddFactAsync(h.Fact(text), Agent, None)).Id;
            await h.ShowInCardAsync(card, id);
            return id;
        }

        var inShadow = await InAsync(shadow, "In a shadow card.");
        var inFlipped = await InAsync(flipped, "In a flipped card.");
        var inBoth = await InAsync(both, "In a card shown by a shadow and a flipped directory.");
        var noCard = (await h.Memory.AddFactAsync(h.Fact("In no card."), Agent, None)).Id;

        var rows = (await AllAsync(h, new FactFilter(OrgScope.PersonalOnly))).ToDictionary(r => r.Fact.Id);

        Assert.Equal((true, "/mem/Shadow/shadowed.md"), (rows[inShadow].FileOwned, rows[inShadow].FileOwnedPath));
        Assert.Equal((false, (string?)null), (rows[inFlipped].FileOwned, rows[inFlipped].FileOwnedPath));
        Assert.Equal((true, "/mem/Flipped/both.md"), (rows[inBoth].FileOwned, rows[inBoth].FileOwnedPath));
        Assert.False(rows[noCard].FileOwned);
        Assert.Equal(2, (await h.Memory.CountFactsAsync(new FactFilter(OrgScope.PersonalOnly), None)).FileOwned);
        Assert.Equal([inShadow, inBoth],
            (await AllAsync(h, new FactFilter(OrgScope.PersonalOnly, FileOwnedOnly: true))).Select(r => r.Fact.Id)
            .Order());
    }

    [Fact]
    public async Task ChipCounts_AreWhatEachWouldLeave()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var w = await SeedAsync(h);
        var (_, shadowCard) = await h.SeedCardAsync("shadowed", org: h.Work);
        var inShadow =
            await h.Memory.AddFactAsync(new NewFact(h.Work, w.Work, FactType.Project, "zeta in a shadow card"), Agent,
                None);
        await h.ShowInCardAsync(shadowCard, inShadow.Id);
        await h.Memory.MarkStaleAsync([w.OwnWork, w.User, inShadow.Id], "x changed", ChangeContext.Hub, None);
        await FactAsync(h, w.OrgDirCard, x => x.CheckId = "file-exists");
        await h.Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<MemoryDbContext>();
            db.Conflicts.Add(new FileConflict
            {
                OrgId = h.Work, CardId = shadowCard, FileFactId = inShadow.Id, HubText = "a", FileText = "b",
                DetectedAt = s.Now
            });
            db.Conflicts.Add(new FileConflict
            {
                OrgId = h.Personal, CardId = shadowCard, FileFactId = w.User, HubText = "a", FileText = "b",
                DetectedAt = s.Now, ResolvedAt = s.Now
            });
            return await db.SaveChangesAsync(ct);
        }, None);
        await h.Memory.RetireFactAsync(new FactRef(w.OrgWide), null, Agent, None);

        foreach (var filter in new[]
                 {
                     new FactFilter(OrgScope.Project(w.Work)),
                     new FactFilter(OrgScope.Project(w.Work), Types: [FactType.Reference]),
                     new FactFilter(OrgScope.Project(w.Work), StaleOnly: true),
                     new FactFilter(OrgScope.Project(w.Work), IncludePersonal: false, IncludeRetired: true)
                 })
        {
            var counts = await h.Memory.CountFactsAsync(filter, None);

            async Task<int> TotalAsync(FactFilter f)
            {
                var total = (await h.Memory.CountFactsAsync(f, None)).Total;
                Assert.Equal(total, (await AllAsync(h, f)).Count);
                return total;
            }

            Assert.Equal(counts.Total, await TotalAsync(filter));
            Assert.Equal(counts.Stale, await TotalAsync(filter with { StaleOnly = true }));
            Assert.Equal(counts.NeedsCheck, await TotalAsync(filter with { NeedsCheckOnly = true }));
            Assert.Equal(counts.Conflicts, await TotalAsync(filter with { ConflictsOnly = true }));
            Assert.Equal(counts.FileOwned, await TotalAsync(filter with { FileOwnedOnly = true }));
            Assert.Equal(counts.PersonalShown,
                (await AllAsync(h, filter with { IncludePersonal = true })).Count(r => r.Group == FactGroup.Personal));
            Assert.Equal(counts.Retired,
                (await AllAsync(h, filter with { IncludeRetired = true })).Count(r => r.Fact.ValidTo is not null));
        }

        var all = await h.Memory.CountFactsAsync(new FactFilter(OrgScope.Project(w.Work)), None);
        Assert.Equal((6, 3, 1, 1, 1, 2, 1),
            (all.Total, all.Stale, all.NeedsCheck, all.Conflicts, all.FileOwned, all.PersonalShown, all.Retired));
    }

    [Fact]
    public async Task Text_FiltersAndKeepsStaleFirst()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var a = (await h.Memory.AddFactAsync(h.Fact("The kettle boils at noon."), Agent, None)).Id;
        h.Time.Advance(TimeSpan.FromSeconds(1));
        var b = (await h.Memory.AddFactAsync(h.Fact("A kettle is blue.", why: "the shop"), Agent, None)).Id;
        h.Time.Advance(TimeSpan.FromSeconds(1));
        var c = (await h.Memory.AddFactAsync(h.Fact("Tea is green.", why: "kettle talk"), Agent, None)).Id;
        h.Time.Advance(TimeSpan.FromSeconds(1));
        await h.Memory.AddFactAsync(h.Fact("Nothing to see."), Agent, None);
        await h.Memory.MarkStaleAsync([a], "x changed", ChangeContext.Hub, None);

        var rows = await AllAsync(h, new FactFilter(OrgScope.PersonalOnly, Text: "kettle"));

        Assert.Equal([a, c, b], rows.Select(r => r.Fact.Id));
        Assert.Equal(3,
            (await h.Memory.CountFactsAsync(new FactFilter(OrgScope.PersonalOnly, Text: "kettle"), None)).Total);
        Assert.Equal([b],
            (await AllAsync(h, new FactFilter(OrgScope.PersonalOnly, Text: "kettle blue"))).Select(r => r.Fact.Id));
        Assert.Empty(await AllAsync(h, new FactFilter(OrgScope.PersonalOnly, Text: "kettle OR \"tea")));
    }

    [Fact]
    public async Task First_Over100_Refused()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var ex = await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.QueryFactsAsync(new FactFilter(OrgScope.PersonalOnly), FactOrder.StaleFirst, null, 101, None));
        Assert.Equal("first 101 is outside 1..100", ex.Message);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.QueryFactsAsync(new FactFilter(OrgScope.PersonalOnly), FactOrder.StaleFirst, null, 0, None));
        Assert.Empty((await h.Memory.QueryFactsAsync(new FactFilter(OrgScope.PersonalOnly), FactOrder.StaleFirst, null,
            100, None)).Rows);
    }

    private static Task<DateTimeOffset?> CheckedAtAsync(MemoryTestHost h, long id)
    {
        return h.Db.Reader.ReadAsync<MemoryDbContext, DateTimeOffset?>(
            async (db, ct) => (await db.Facts.SingleAsync(f => f.Id == id, ct)).CheckedAt, None);
    }

    [Fact]
    public async Task CheckedAt_CheckSwapped_Resets_KindChangeKeeps()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: new TwoChecks());
        var f = await h.Memory.AddFactAsync(h.Fact("Checked.") with { CheckId = "file-exists", CheckArgs = "{}" },
            Agent, None);
        var at = h.Time.GetUtcNow();

        async Task<FactView> CheckedAsync()
        {
            await h.Memory.MarkCheckedAsync(f.Id, at, ChangeContext.Hub, None);
            return await h.Memory.GetFactAsync(new FactRef(f.Id), None);
        }

        var v = await CheckedAsync();
        v = await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(Kind: "rule"), v.Revision, Agent, None);
        Assert.Equal(at, await CheckedAtAsync(h, f.Id));
        await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(CheckArgs: "{\"path\":\"b\"}"), v.Revision,
            Agent, None);
        Assert.Null(await CheckedAtAsync(h, f.Id));
        v = await CheckedAsync();
        await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch(CheckId: "url-ok"), v.Revision, Agent, None);
        Assert.Null(await CheckedAtAsync(h, f.Id));
        Assert.True(Assert.Single(await AllAsync(h, new FactFilter(OrgScope.PersonalOnly))).NeedsCheck);
    }

    [Fact]
    public async Task CheckedAt_Supersede_CarriedOnlyWithTheSameCheck()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: new TwoChecks());
        var f = await h.Memory.AddFactAsync(h.Fact("Old words.") with { CheckId = "file-exists", CheckArgs = "{}" },
            Agent, None);
        var at = h.Time.GetUtcNow();
        await h.Memory.MarkCheckedAsync(f.Id, at, ChangeContext.Hub, None);
        f = await h.Memory.GetFactAsync(new FactRef(f.Id), None);

        var next = await h.Memory.UpdateFactAsync(new FactRef(f.Id), new FactPatch("New words."), f.Revision, Agent,
            None);
        Assert.Equal(at, await CheckedAtAsync(h, next.Id));
        Assert.False(Assert.Single(await AllAsync(h, new FactFilter(OrgScope.PersonalOnly))).NeedsCheck);

        var third = await h.Memory.UpdateFactAsync(new FactRef(next.Id),
            new FactPatch("Newer words.", CheckId: "url-ok"), next.Revision, Agent, None);
        Assert.Null(await CheckedAtAsync(h, third.Id));
    }

    [Fact]
    public async Task CheckedAt_Merge_TravelsWithTheCheck()
    {
        await using var h = await MemoryTestHost.CreateAsync(checks: new TwoChecks());
        var at = h.Time.GetUtcNow();
        var keep = await h.Memory.AddFactAsync(h.Fact("Kept, no check."), Agent, None);
        var drop = await h.Memory.AddFactAsync(
            h.Fact("Dropped, checked.") with { CheckId = "file-exists", CheckArgs = "{}" }, Agent, None);
        await h.Memory.MarkCheckedAsync(drop.Id, at, ChangeContext.Hub, None);
        await h.Memory.MergeFactsAsync(new FactRef(keep.Id), new FactRef(drop.Id), ChangeContext.Owner, None);
        Assert.Equal(at, await CheckedAtAsync(h, keep.Id));

        var keep2 = await h.Memory.AddFactAsync(
            h.Fact("Kept, same check never ran.") with { CheckId = "file-exists", CheckArgs = "{}" }, Agent, None);
        var drop2 = await h.Memory.AddFactAsync(
            h.Fact("Dropped, same check ran.") with { CheckId = "file-exists", CheckArgs = "{}" }, Agent, None);
        await h.Memory.MarkCheckedAsync(drop2.Id, at, ChangeContext.Hub, None);
        await h.Memory.MergeFactsAsync(new FactRef(keep2.Id), new FactRef(drop2.Id), ChangeContext.Owner, None);
        Assert.Equal(at, await CheckedAtAsync(h, keep2.Id));

        var keep3 = await h.Memory.AddFactAsync(
            h.Fact("Kept, other check.") with { CheckId = "url-ok", CheckArgs = "{}" }, Agent, None);
        var drop3 = await h.Memory.AddFactAsync(
            h.Fact("Dropped, checked too.") with { CheckId = "file-exists", CheckArgs = "{}" }, Agent, None);
        await h.Memory.MarkCheckedAsync(drop3.Id, at, ChangeContext.Hub, None);
        await h.Memory.MergeFactsAsync(new FactRef(keep3.Id), new FactRef(drop3.Id), ChangeContext.Owner, None);
        Assert.Null(await CheckedAtAsync(h, keep3.Id));
    }

    [Fact]
    public async Task Text_ControlCharacters_NeverThrow()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var kettle = (await h.Memory.AddFactAsync(h.Fact("The kettle boils."), Agent, None)).Id;

        foreach (var text in new[] { "kettle\0x", "\0\u0001" })
        {
            Assert.Empty(await AllAsync(h, new FactFilter(OrgScope.PersonalOnly, Text: text)));
            Assert.Equal(0,
                (await h.Memory.CountFactsAsync(new FactFilter(OrgScope.PersonalOnly, Text: text), None)).Total);
        }

        Assert.Equal([kettle],
            (await AllAsync(h, new FactFilter(OrgScope.PersonalOnly, Text: "kettle\0"))).Select(r => r.Fact.Id));
        Assert.Empty((await h.Memory.SearchFactsPageAsync("kettle\0x", OrgScope.PersonalOnly, 10, None)).Hits);
        Assert.Equal([kettle],
            (await h.Memory.SearchFactsAsync("\u0001kettle\0", OrgScope.PersonalOnly, 10, None)).Select(x => x.Id));
        Assert.Equal("query holds no words", (await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.SearchFactsAsync("\0", OrgScope.PersonalOnly, 10, None))).Message);
    }

    [Fact]
    public async Task Superseded_CountedOnce()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var old = await h.Memory.AddFactAsync(h.Fact("Old words."), Agent, None);
        var next = await h.Memory.UpdateFactAsync(new FactRef(old.Id), new FactPatch("New words."), old.Revision, Agent,
            None);

        var live = await h.Memory.CountFactsAsync(new FactFilter(OrgScope.PersonalOnly), None);
        Assert.Equal((1, 1), (live.Total, live.Retired));
        Assert.Equal([next.Id], (await AllAsync(h, new FactFilter(OrgScope.PersonalOnly))).Select(r => r.Fact.Id));
        var withRetired =
            await h.Memory.CountFactsAsync(new FactFilter(OrgScope.PersonalOnly, IncludeRetired: true), None);
        Assert.Equal((2, 1), (withRetired.Total, withRetired.Retired));
        Assert.Equal([old.Id, next.Id],
            (await AllAsync(h, new FactFilter(OrgScope.PersonalOnly, IncludeRetired: true))).Select(r => r.Fact.Id)
            .Order());
    }

    private sealed class World
    {
        public long Mine, Work;

        public long OwnMine,
            OwnWork,
            WorkCardInWorkDir,
            OrgWide,
            OrgDirCard,
            User,
            Feedback,
            PersonalWide,
            PersonalNote;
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