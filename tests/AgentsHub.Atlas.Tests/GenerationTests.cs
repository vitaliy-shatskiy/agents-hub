using System.Reflection;
using AgentsHub.Atlas.Domain;
using AgentsHub.Atlas.Overlay;
using AgentsHub.Atlas.Persistence;
using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Atlas.Tests;

public sealed partial class GenerationTests
{
    private const string Hooks = "parser:settings-hooks";
    private const string Skills = "parser:skills";

    private static readonly NodeRef Hook = new("hook", "Stop:x");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NodeRef Script(string name)
    {
        return new NodeRef("script", $"/t/{name}.js");
    }

    private static AtlasSlot Settings(long org, params string[] scripts)
    {
        return new AtlasSlot(org, Hooks, "/t/settings.json",
            [.. scripts.Select(s => new EdgeDraft(Hook, "runs", Script(s)))], [],
            Attrs: [new NodeAttrDraft(Hook, """{"event":"Stop"}""")]);
    }

    private static AtlasSlot Skill(long org, string name, params string[] scripts)
    {
        return new AtlasSlot(org, Skills, $"/w/{name}/SKILL.md",
            [.. scripts.Select(s => new EdgeDraft(new NodeRef("skill", name), "references", Script(s)))], []);
    }

    private static AtlasSnapshot Snapshot(AtlasTestHost h, params AtlasSlot[] slots)
    {
        return new AtlasSnapshot([], slots, 0, [], [], [], null, h.Personal);
    }

    private static Task<(AtlasIngestResult Result, AtlasGenerationView Generation)> PushAsync(AtlasTestHost h,
        AtlasSnapshot snapshot, int problems = 0, int notes = 0,
        bool allowLargeDrop = false)
    {
        return h.Generations.IngestAsync(h.Graph, snapshot, problems, notes, ChangeContext.Owner, Ct, allowLargeDrop);
    }

    private static Task<long> GenerationRowsAsync(AtlasTestHost h)
    {
        return h.Db.ScalarAsync("SELECT count(*) FROM atlas_Generation");
    }

    private static DateTimeOffset Tick(AtlasTestHost h)
    {
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        return h.Db.Time.GetUtcNow();
    }

    [Fact]
    public void AtlasModel_KeepsPrefixLogEntityAndRevision()
    {
        Assert.Empty(ModelContract.Violations(ModelContract.ModelOf<AtlasDbContext>(), "atlas_"));
    }

    [Fact]
    public async Task Push_WritesOneGeneration_WithTheCounts()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var before = h.Db.Time.GetUtcNow();

        var (result, generation) = await PushAsync(h,
            Snapshot(h, Settings(h.Personal, "a", "b"), Skill(h.Personal, "steep", "a")), 3, 2);

        Assert.Equal((2, 3, 0, 0), (result.Slots, result.Added, result.Removed, result.Dropped));
        Assert.Equal((AtlasGeneration.ByPush, 2, 3, 0, 0, 0, 3, 2),
            (generation.By, generation.Slots, generation.Added, generation.Removed, generation.Dropped,
                generation.AttrsChanged, generation.Problems, generation.Notes));
        Assert.True(before <= generation.StartedAt && generation.StartedAt <= generation.At, $"{generation}");
        Assert.Equal(1, await GenerationRowsAsync(h));
        Assert.Equal(1, await h.Db.ScalarAsync("SELECT count(*) FROM atlas_GenerationOrg"));
        var (items, more) = await h.Generations.PageAsync([h.Personal], null, 10, Ct);
        Assert.False(more);
        Assert.Equal(generation, Assert.Single(items));
        Assert.Equal(["atlas-generation", "atlas-generation-org"],
            (await h.Db.LogAsync()).Where(r => r.Entity.StartsWith("atlas-", StringComparison.Ordinal))
            .Select(r => r.Entity).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        var refused = Settings(h.Personal, "c") with
        {
            SourcePath = "/t/big.json",
            Attrs = [new NodeAttrDraft(Hook, "{\"v\":\"" + new string('a', AttrJson.MaxNodeBytes) + "\"}")]
        };
        var (withRefusal, second) = await PushAsync(h,
            Snapshot(h, Settings(h.Personal, "a", "b"), Skill(h.Personal, "steep", "a"), refused), 3);
        Assert.Single(withRefusal.Errors);
        Assert.Equal(4, second.Problems);
    }

    [Fact]
    public async Task Push_TheGeneration_NamesTheViewsItsOriginsFeed()
    {
        await using var h = await AtlasTestHost.CreateAsync();

        var (_, generation) = await PushAsync(h, Snapshot(h, Settings(h.Personal, "a"), Skill(h.Personal, "steep", "a")));

        Assert.Equal([AtlasView.Landscape, AtlasView.Hooks], generation.Views);
        Assert.Equal([AtlasView.Landscape, AtlasView.Hooks],
            Assert.Single((await h.Generations.PageAsync([h.Personal], null, 10, Ct)).Items).Views);
        Assert.Equal([AtlasView.Project, AtlasView.Matrix], AtlasViews.Of(["parser:csproj"]));
        Assert.Equal([AtlasView.Project], AtlasViews.Of([CommitCounts.Origin]));
        Assert.Empty(AtlasViews.Of(["parser:unknown"]));
    }

    [Fact]
    public async Task RefusedPush_WritesNoGeneration()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await PushAsync(h, Snapshot(h, Settings(h.Personal, "a", "b", "c")));
        Assert.Equal(1, await GenerationRowsAsync(h));
        var seen = (await h.Db.LogAsync()).Count;

        await Assert.ThrowsAsync<RefusedException>(() => PushAsync(h, Snapshot(h)));
        await Assert.ThrowsAsync<RefusedException>(() =>
            PushAsync(h, Snapshot(h, Settings(h.Personal, "a", "b", "c") with { Origin = "parser:made-up" })));
        await Assert.ThrowsAsync<RefusedException>(() => PushAsync(h, Snapshot(h, Settings(h.Personal, "a", "b", "c"),
            new AtlasSlot(h.Personal, Skills, "/t/SKILL.md", [new EdgeDraft(Hook, "runs", new NodeRef("task", "DM-1"))],
                []))));

        Assert.Equal(1, await GenerationRowsAsync(h));
        Assert.Equal(0,
            await h.Db.ScalarAsync(
                "SELECT count(*) FROM atlas_GenerationOrg WHERE GenerationId <> (SELECT min(Id) FROM atlas_Generation)"));
        Assert.Equal(seen, (await h.Db.LogAsync()).Count);
        await PushAsync(h, Snapshot(h), allowLargeDrop: true);
        Assert.Equal(2, await GenerationRowsAsync(h));
    }

    [Fact]
    public async Task NoOpPush_StillAGeneration_ZeroCounts()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var snapshot = Snapshot(h, Settings(h.Personal, "a", "b"), Skill(h.Personal, "steep", "a"));
        var (_, first) = await PushAsync(h, snapshot);
        var later = Tick(h);

        var (result, again) = await PushAsync(h, snapshot);

        Assert.Equal((0, 0, 0), (result.Added, result.Removed, result.Dropped));
        Assert.Equal((2, 0, 0, 0, 0), (again.Slots, again.Added, again.Removed, again.Dropped, again.AttrsChanged));
        Assert.True(again.Id > first.Id);
        Assert.True(again.At >= later && again.At > first.At,
            $"{first.At:O} {again.At:O}"); // "generated" moves on a push that changed nothing
        Assert.Equal(again, (await h.Generations.PageAsync([h.Personal], null, 1, Ct)).Items[0]);
    }

    [Fact]
    public async Task Generation_CountsPerOrg_ScopeOnly()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var (_, both) = await PushAsync(h, Snapshot(h, Settings(h.Personal, "a"), Skill(h.Work, "acme", "w1", "w2")), 5, 1);

        var personal = Assert.Single((await h.Generations.PageAsync([h.Personal], null, 10, Ct)).Items);
        var work = Assert.Single((await h.Generations.PageAsync([h.Work], null, 10, Ct)).Items);
        var all = Assert.Single((await h.Generations.PageAsync([h.Personal, h.Work], null, 10, Ct)).Items);

        Assert.Equal((1, 1), (personal.Slots, personal.Added));
        Assert.Equal((1, 2), (work.Slots, work.Added));
        Assert.Equal((2, 3, 5, 1), (all.Slots, all.Added, all.Problems, all.Notes));
        Assert.Equal(all, both);
        Assert.Equal([h.Personal], personal.CountedOrgIds);
        Assert.Equal([h.Work], work.CountedOrgIds);
        Assert.Equal(new[] { h.Personal, h.Work }.Order(), all.CountedOrgIds);
        Assert.Equal((0, 0, 0, 0), (personal.Problems, personal.Notes, work.Problems, work.Notes));

        Tick(h);
        var (dropped, _) = await PushAsync(h, Snapshot(h, Settings(h.Personal, "a")), allowLargeDrop: true);
        Assert.Equal((1, 2), (dropped.Dropped, dropped.Removed));
        var (personalNow, _) = await h.Generations.PageAsync([h.Personal], null, 1, Ct);
        var (workNow, _) = await h.Generations.PageAsync([h.Work], null, 1, Ct);
        Assert.Equal((0, 0, 1), (personalNow[0].Dropped, personalNow[0].Removed, personalNow[0].Slots));
        Assert.Equal((1, 2, personalNow[0].Id), (workNow[0].Dropped, workNow[0].Removed, workNow[0].Id));

        Tick(h);
        await PushAsync(h, Snapshot(h, Settings(h.Personal, "a"), Skill(h.Work, "acme", "w1")));
        var (_, workOnly) = await PushAsync(h,
            new AtlasSnapshot([], [Settings(h.Personal, "a") with { Keep = true }, Skill(h.Work, "acme", "w1")], 0, [],
                [], [], null, h.Personal));
        Assert.DoesNotContain(workOnly.Id,
            (await h.Generations.PageAsync([h.Personal], null, 50, Ct)).Items.Select(g => g.Id));
        Assert.Contains(workOnly.Id, (await h.Generations.PageAsync([h.Work], null, 50, Ct)).Items.Select(g => g.Id));
    }

    [Fact]
    public async Task RefusedSlots_CountTheirOrg_ProblemsNeverLeakToAnotherScope()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var huge = "{\"v\":\"" + new string('a', AttrJson.MaxNodeBytes) + "\"}";
        var refusedWork = Skill(h.Work, "acme", "w1") with
        {
            Attrs = [new NodeAttrDraft(new NodeRef("skill", "acme"), huge)]
        };

        var (mixed, generation) = await PushAsync(h, Snapshot(h, Settings(h.Personal, "a"), refusedWork));
        Assert.Single(mixed.Errors);
        var personal = Assert.Single((await h.Generations.PageAsync([h.Personal], null, 10, Ct)).Items);
        var both = Assert.Single((await h.Generations.PageAsync([h.Personal, h.Work], null, 10, Ct)).Items);
        Assert.Equal((1, 0), (personal.Slots, personal.Problems));
        Assert.Equal((1, 1, generation.Id), (both.Slots, both.Problems, both.Id));
        Assert.Equal(0, Assert.Single((await h.Generations.PageAsync([h.Work], null, 10, Ct)).Items).Slots);

        var (_, alone) = await PushAsync(h,
            new AtlasSnapshot([], [Settings(h.Personal, "a") with { Keep = true }, refusedWork], 0, [], [], [], null,
                h.Personal), 2);
        Assert.DoesNotContain(alone.Id,
            (await h.Generations.PageAsync([h.Personal], null, 50, Ct)).Items.Select(g => g.Id));
        Assert.Equal(3,
            (await h.Generations.PageAsync([h.Work], null, 50, Ct)).Items.Single(g => g.Id == alone.Id).Problems);

        var (_, kept) = await PushAsync(h,
            new AtlasSnapshot([], [Settings(h.Personal, "a") with { Keep = true }], 0, [], [], [], null, h.Personal),
            4);
        var seenKept = (await h.Generations.PageAsync([h.Personal], null, 50, Ct)).Items.Single(g => g.Id == kept.Id);
        Assert.Equal((0, 0, 0), (seenKept.Slots, seenKept.Problems, seenKept.Notes));
    }

    [Fact]
    public async Task PushFailingAfterItsFirstWrite_StillAGeneration_OfWhatWasWritten()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        using var cancelled = new CancellationTokenSource();
        var failing = DispatchProxy.Create<IGraphService, FailingSecondWrite>();
        ((FailingSecondWrite)failing).Inner = h.Graph;
        ((FailingSecondWrite)failing).Cancel = cancelled;

        await Assert.ThrowsAsync<IOException>(() => h.Generations.IngestAsync(failing,
            Snapshot(h, Settings(h.Personal, "a", "b"), Skill(h.Personal, "steep", "a")),
            1, 0, ChangeContext.Owner, cancelled.Token));

        var generation = Assert.Single((await h.Generations.PageAsync([h.Personal], null, 10, Ct)).Items);
        Assert.Equal((1, 2, 1), (generation.Slots, generation.Added, generation.Problems));
        var refusing = DispatchProxy.Create<IGraphService, FailingSecondWrite>();
        ((FailingSecondWrite)refusing).Inner = h.Graph;
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Generations.IngestAsync(refusing, Snapshot(h), 0, 0, ChangeContext.Owner, Ct));
        Assert.Equal(1, await GenerationRowsAsync(h));
        Assert.True(cancelled.IsCancellationRequested);
    }

    [Fact]
    public async Task PushCancelledAfterItsLastWrite_StillRecordsItsGeneration()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        using var cancelled = new CancellationTokenSource();
        var proxy = DispatchProxy.Create<IGraphService, FailingSecondWrite>();
        var p = (FailingSecondWrite)proxy;
        (p.Inner, p.Cancel, p.Fail, p.CancelAfter) = (h.Graph, cancelled, false, 2);

        var (result, generation) = await h.Generations.IngestAsync(proxy,
            Snapshot(h, Settings(h.Personal, "a", "b"), Skill(h.Personal, "steep", "a")), 0, 0,
            ChangeContext.Owner, cancelled.Token);

        Assert.True(cancelled.IsCancellationRequested);
        Assert.Equal((2, 3), (result.Slots, result.Added));
        Assert.Equal((2, 3), (generation.Slots, generation.Added));
        Assert.Equal(1, await GenerationRowsAsync(h));
    }

    [Fact]
    public async Task Push_ProblemCounts_ShownOnlyToAScopeThatSeesEveryTreeItRead()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var snapshot = new AtlasSnapshot([new IndexRoot("C:/p", h.Personal), new IndexRoot("C:/w", h.Work)],
            [Settings(h.Personal, "a")], 0, [], [], [], null,
            h.Personal);

        var (_, generation) = await PushAsync(h, snapshot, 3, 2);

        var personal = Assert.Single((await h.Generations.PageAsync([h.Personal], null, 10, Ct)).Items);
        var work = Assert.Single((await h.Generations.PageAsync([h.Work], null, 10, Ct)).Items);
        var both = Assert.Single((await h.Generations.PageAsync([h.Personal, h.Work], null, 10, Ct)).Items);
        Assert.Equal((1, 0, 0, true), (personal.Slots, personal.Problems, personal.Notes, personal.Counted));
        Assert.Equal((0, 0, false),
            (work.Slots, work.Problems, work.Counted));
        Assert.Equal((1, 3, 2, generation.Id), (both.Slots, both.Problems, both.Notes, both.Id));
    }

    [Fact]
    public async Task RefreshProblems_OnlyItsOwnSourcesCount_NotTheCitedSourcesOfOtherOrgs()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var tmp = Directory.CreateTempSubdirectory("atlas-gen-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(tmp, "A"));
            await File.WriteAllTextAsync(Path.Combine(tmp, "A", "A.csproj"), "<Project />\n", Ct);
            var sources = new AtlasSources(new AtlasOptions(new HarnessOptions(tmp), new ProjectOptions(), h.Personal,
                [new IndexRoot(tmp, h.Personal)]));
            var run = new IndexRun(1, 1, 0, [], [
                    TextRefScan.NormalizePath(Path.Combine(tmp, "A", "A.csproj")) +
                    ": parser csproj: broken",
                    "file:C:/elsewhere/work/x.cs: cannot read it",
                    "observer Drift: failed"
                ], 0,
                [
                    TextRefScan.NormalizePath(Path.Combine(tmp, "A")) + "/big.json: 9 bytes, over the cap; not read",
                    "file:C:/elsewhere/y.md: cannot be looked at now"
                ]);

            await new AtlasRefreshJob(new FixedRun(run), sources, h.Generations).RunAsync(null, Ct);

            var generation = Assert.Single((await h.Generations.PageAsync([h.Personal], null, 10, Ct)).Items);
            Assert.Equal((1, 1), (generation.Problems - CatalogProblems(sources), generation.Notes));
        }
        finally
        {
            TempDirs.DeleteTree(tmp);
        }

        static int CatalogProblems(AtlasSources s)
        {
            return (s.Options.ConfigProblems?.Count ?? 0) + (s.Harness.IsRead ? s.Harness.Catalog.Problems.Count : 1)
                                                          + (s.Project.IsRead
                                                              ? s.Project.Catalog.Repos.Sum(r =>
                                                                  s.Project.Catalog.For(r).Problems.Count)
                                                              : 1);
        }
    }

    [Fact]
    public async Task Generations_KeysetNewestFirst()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var ids = new List<long>();
        for (var i = 0; i < 5; i++)
        {
            Tick(h);
            ids.Add((await PushAsync(h, Snapshot(h, Settings(h.Personal, "a", $"s{i}")), allowLargeDrop: true)).Generation
                .Id);
        }

        var first = await h.Generations.PageAsync([h.Personal], null, 2, Ct);
        var second = await h.Generations.PageAsync([h.Personal], first.Items[^1].Id, 2, Ct);
        var last = await h.Generations.PageAsync([h.Personal], second.Items[^1].Id, 2, Ct);

        Assert.Equal([ids[4], ids[3]], first.Items.Select(g => g.Id));
        Assert.True(first.HasMore);
        Assert.Equal([ids[2], ids[1]], second.Items.Select(g => g.Id));
        Assert.True(second.HasMore);
        Assert.Equal([ids[0]], last.Items.Select(g => g.Id));
        Assert.False(last.HasMore);
        Assert.True(first.Items[0].At > first.Items[1].At);
        foreach (var limit in (int[])[0, 51])
            await Assert.ThrowsAsync<RefusedException>(() => h.Generations.PageAsync([h.Personal], null, limit, Ct));
        Assert.Equal(5, (await h.Generations.PageAsync([h.Personal], null, 50, Ct)).Items.Count);
        var service = new AtlasService(h.Graph, h.Ubt, h.Generations);
        Assert.Equal(first.Items, (await service.GenerationsAsync([h.Personal], null, 2, Ct)).Items);
    }

    [Fact]
    public async Task Generation_SurvivesRestart()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var (_, generation) = await PushAsync(h, Snapshot(h, Settings(h.Personal, "a")), 1);

        await h.RestartAsync();

        Assert.Equal(generation, Assert.Single((await h.Generations.PageAsync([h.Personal], null, 10, Ct)).Items));
        var (_, next) = await PushAsync(h, Snapshot(h, Settings(h.Personal, "a")));
        Assert.True(next.Id > generation.Id);
    }
}
