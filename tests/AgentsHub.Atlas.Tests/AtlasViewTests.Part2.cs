using System.Globalization;
using System.Text.Json;
using AgentsHub.Core;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Scheduling;
using AgentsHub.Ubt.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.Atlas.Tests;

public sealed partial class AtlasViewTests
{
    [Fact]
    public async Task Units_EqualTheFixtureCardCounts()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await PushCafeAsync(h);
        await SeedUnitsAsync(h);
        var (scenarios, scenarioCounts) = await ScenarioSetAsync(h);
        var service = Service(h);
        var cards = await service.HomeAsync(Personal(h), Ct);
        var root = TextRefScan.NormalizePath(cafe.Root)!;
        var views = new List<object>();
        foreach (var view in Enum.GetValues<AtlasView>())
        {
            var set = await service.ViewAsync(view, Personal(h), null, Ct);
            if (view == AtlasView.Dynamic)
            {
                set = new AtlasSet(view,
                    [
                        .. scenarios.Nodes.Select(n => new AtlasNodeView(n.Node, n.Attrs,
                            n.Attrs.Count > 0 ? n.Attrs[0].SourcePath : null, null, []))
                    ],
                    [.. scenarios.Edges.Select(e => new AtlasEdgeView(e.Edge, e.Line, e.Attrs))], scenarios.NodesCapped,
                    scenarios.EdgesCapped, scenarios.EdgesTotal, null, null);
                Assert.Equal(AtlasViews.Units(view, AtlasViews.InputsOf(scenarioCounts)),
                    AtlasViews.Units(view, AtlasViews.InputsOf(set)));
            }

            var units = AtlasViews.Units(view, AtlasViews.InputsOf(set));
            if (view != AtlasView.Dynamic)
                Assert.Equal(units, cards.Single(c => c.View == view).Units);
            views.Add(FixtureOf(set, units, root));
        }

        // the web's cardCounts test reads this fixture: both sides count one set
        var rules = new
        {
            units =
                "D180: landscape, decisions, hooks, deployment - nodes, edges; project - repositories (repo), containers, components; dynamic - scenarios, steps (the sum of every attribute row's steps array length); data model - tables, modules (distinct values of the attribute rows' module, compared as the stored JSON text: \"1\" is not 1, 1.5 is not 1.50; null, arrays and objects are no module), references (edges of kind references from a table to a table); matrix - projects (solution-project and test-project), packages, references",
            json =
                "an attribute row's json and an edge's attrs are the stored canonical JSON strings, numbers as spelled",
            dynamic =
                "the Dynamic view has no origin yet: its entry is a scenarios set of origin parser:units-scenarios"
        };
        var json = JsonSerializer.Serialize(
            new
            {
                note = "written by AtlasViewTests.Units_EqualTheFixtureCardCounts; read by core/src/atlas units tests",
                rules, views
            },
            Indented).ReplaceLineEndings("\n") + "\n";
        var path = Path.Combine(RepoRoot.Find(), "tests", "AgentsHub.Atlas.Tests", "Fixtures", "atlas-cafe-set.json");
        var old = File.Exists(path) ? await File.ReadAllTextAsync(path, Ct) : null;
        if (!string.Equals(old, json, StringComparison.Ordinal))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, json, Ct);
        }

        Assert.True(string.Equals(old, json, StringComparison.Ordinal), "atlas-cafe-set.json was out of date and is written again: commit it");
        Assert.Contains(cards, c => c.View == AtlasView.Landscape && c.Units[0].Count > 0);
        Assert.Equal(7, cards.Single(c => c.View == AtlasView.DataModel).Units.Single(u => string.Equals(u.Unit, "modules", StringComparison.Ordinal)).Count);
        Assert.Equal([new AtlasUnit("repositories", 1), new AtlasUnit("containers", 6), new AtlasUnit("components", 6)],
            cards.Single(c => c.View == AtlasView.Project).Units);
        Assert.Equal([new AtlasUnit("scenarios", 3), new AtlasUnit("steps", 5)],
            AtlasViews.Units(AtlasView.Dynamic, AtlasViews.InputsOf(scenarioCounts)));
        Assert.True(cards.Single(c => c.View == AtlasView.Deployment).Units[0].Count > 0);
    }

    /// <summary>A set as the GraphQL layer returns it, with no store id or time and the temp root as <c>{root}</c>; an edge's id is its place.</summary>
    private static object FixtureOf(AtlasSet set, IReadOnlyList<AtlasUnit> units, string root)
    {
        string R(string? s)
        {
            return s?.Replace(root, "{root}", StringComparison.OrdinalIgnoreCase) ?? "";
        }

        var edges = set.Edges.Select(e => new
        {
            from = R(e.Edge.From.ToString()), to = R(e.Edge.To.ToString()), kind = e.Edge.Kind,
            origin = e.Edge.Origin,
            sourcePath = R(e.Edge.SourcePath), line = e.Line, attrs = e.Attrs, work = false
        })
            .OrderBy(e => e.from, StringComparer.Ordinal).ThenBy(e => e.kind, StringComparer.Ordinal)
            .ThenBy(e => e.to, StringComparer.Ordinal)
            .ThenBy(e => e.origin, StringComparer.Ordinal).ThenBy(e => e.sourcePath, StringComparer.Ordinal).ToList();
        return new
        {
            view = set.View.ToString(),
            nodes = set.Nodes.Select(n => new
            {
                @ref = R(n.Node.Ref.ToString()), kind = n.Node.Ref.Kind, key = R(n.Node.Ref.Key),
                label = R(n.Node.Label), work = false, unresolved = n.Node.IsUnresolved,
                // one row per (origin, source path): a node two files of one origin attribute has two
                attrs = n.Attrs.Select(a => new
                { origin = a.Origin, sourcePath = R(a.SourcePath), line = a.Line, json = R(a.Json) }),
                sourcePath = n.SourcePath is null ? null : R(n.SourcePath),
                line = n.Line, projectKeys = n.ProjectKeys
            }).OrderBy(n => n.@ref, StringComparer.Ordinal).ToList(),
            edges = edges.Select((e, i) => new
            {
                id = i.ToString(CultureInfo.InvariantCulture), e.from, e.to, e.kind, e.origin, e.sourcePath, e.line,
                e.attrs, e.work
            }),
            server = new { nodesCapped = set.NodesCapped, edgesCapped = set.EdgesCapped, edgesTotal = set.EdgesTotal },
            units = units.Select(u => new { unit = u.Unit, count = u.Count })
        };
    }

    [Fact]
    public async Task Home_CardUnits_EqualViewSets_CappedSaysPlus()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await PushCafeAsync(h);
        await SeedUnitsAsync(h);
        foreach (var capped in new[] { false, true })
        {
            if (capped)
            {
                await SeedTablesAsync(h, 2100);
                await GenerationAsync(h, h.Personal);
            }

            var service = Service(h);
            var cards = await service.HomeAsync(Personal(h), Ct);
            Assert.Equal(Enum.GetValues<AtlasView>(), cards.Select(c => c.View));
            foreach (var card in cards)
            {
                var set = await service.ViewAsync(card.View, Personal(h), null, Ct);
                Assert.Equal(AtlasViews.Units(card.View, AtlasViews.InputsOf(set)), card.Units);
                Assert.Equal(set.NodesCapped || set.EdgesCapped, card.Capped);
            }

            var model = cards.Single(c => c.View == AtlasView.DataModel);
            Assert.Equal(capped, model.Capped);
        }
    }

    [Fact]
    public async Task AttrsCap_RowsStay_CutToTheCountedFields_CardEqualsTheCappedSet()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await WriteAsync(h, h.Personal, EfModel, "C:/home/Big.cs", [new EdgeDraft(T("t01"), EdgeKinds.References, T("t02"))],
        [
            .. Enumerable.Range(1, 30).Select(i => new NodeAttrDraft(T($"t{i:D2}"),
                $$"""{"columns":[{"name":"Id","type":"long"}],"module":"m{{i % 7}}"}""", i)),
            new NodeAttrDraft(new NodeRef(NodeKinds.File, "C:/home/Big.cs"), """{"lines":120}""", 99)
        ]);
        await GenerationAsync(h, h.Personal);
        h.Graph.SetAttrChars = 200;

        var service = Service(h);
        var set = await service.ViewAsync(AtlasView.DataModel, Personal(h), null, Ct);
        var card = (await service.HomeAsync(Personal(h), Ct)).Single(c => c.View == AtlasView.DataModel);

        Assert.True(set.AttrsCapped);
        Assert.Equal(AtlasViews.Units(AtlasView.DataModel, AtlasViews.InputsOf(set)), card.Units);
        Assert.Equal(7, card.Units.Single(u => string.Equals(u.Unit, "modules", StringComparison.Ordinal)).Count);
        // a table past the cap keeps its row, cut to the field the units count; a file (no counted field) keeps its row as {}
        var last = set.Nodes.Single(n => n.Node.Ref == T("t30"));
        Assert.Equal(("""{"module":"m2"}""", "C:/home/Big.cs", 30),
            (Assert.Single(last.Attrs).Json, last.SourcePath, last.Line));
        var file = set.Nodes.Single(n => string.Equals(n.Node.Ref.Kind, NodeKinds.File, StringComparison.Ordinal));
        Assert.Equal(("{}", "C:/home/Big.cs", 99), (Assert.Single(file.Attrs).Json, file.SourcePath, file.Line));
        Assert.Contains("columns", set.Nodes.Single(n => n.Node.Ref == T("t01")).Attrs[0].Json,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Home_BuildsNoSet()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await SeedTablesAsync(h, 30);
        await GenerationAsync(h, h.Personal);
        var (graph, recorder) = Recording<IGraphService>(h.Graph);

        var cards = await Service(h, graph).HomeAsync(Personal(h), Ct);

        Assert.Equal(8, cards.Count);
        Assert.Equal(8, recorder.Calls.Count(c => string.Equals(c, nameof(IGraphService.ParsedSetCountsNarrowedAsync), StringComparison.Ordinal)));
        Assert.DoesNotContain(nameof(IGraphService.ParsedSetNarrowedAsync), recorder.Calls, StringComparer.Ordinal);
        Assert.DoesNotContain(nameof(IGraphService.NodeSourcesNarrowedAsync), recorder.Calls, StringComparer.Ordinal);
        Assert.Equal([new AtlasUnit("tables", 30), new AtlasUnit("modules", 7), new AtlasUnit("references", 1)],
            cards.Single(c => c.View == AtlasView.DataModel).Units);
    }

    [Fact]
    public async Task Home_Cache_DroppedByANewGeneration()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await SeedTablesAsync(h, 3);
        await GenerationAsync(h, h.Personal);
        var (graph, recorder) = Recording<IGraphService>(h.Graph);
        var service = Service(h, graph);

        static int Tables(IReadOnlyList<AtlasCard> cards)
        {
            return cards.Single(c => c.View == AtlasView.DataModel).Units[0].Count;
        }

        Assert.Equal(3, Tables(await service.HomeAsync(Personal(h), Ct)));
        await SeedTablesAsync(h, 5); // written outside a generation: the cards stay as generated
        Assert.Equal(3, Tables(await service.HomeAsync(Personal(h), Ct)));
        Assert.Equal(8, recorder.Calls.Count(c => string.Equals(c, nameof(IGraphService.ParsedSetCountsNarrowedAsync), StringComparison.Ordinal)));
        Assert.Equal(5, Tables(await service.HomeAsync(Scope(h.Personal, h.Work), Ct)));

        await GenerationAsync(h, h.Personal);

        Assert.Equal(5, Tables(await service.HomeAsync(Personal(h), Ct)));
    }

    [Fact]
    public async Task HomeScenarios_OneNarrowedRead_CachedPerGeneration()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        const string steps = """{"name":"S","actors":[],"steps":[{"n":1}]}""";

        static NodeAttrDraft S(string key)
        {
            return new NodeAttrDraft(new NodeRef(NodeKinds.Scenario, key), steps);
        }

        await WriteAsync(h, h.Personal, "parser:scenarios", "C:/r/planned/scenarios.json", [],
            [S("r@scenario:write"), S("r@scenario:read")]);
        await GenerationAsync(h, h.Personal);
        var (graph, recorder) = Recording<IGraphService>(h.Graph);
        var service = Service(h, graph);

        async Task<List<string>> KeysAsync(int limit)
        {
            return [.. (await service.ScenariosAsync(Personal(h), limit, Ct)).Select(n => n.Ref.Key)];
        }

        Assert.Equal(["r@scenario:read", "r@scenario:write"], await KeysAsync(200));
        Assert.Equal(["r@scenario:read"], await KeysAsync(1));
        await WriteAsync(h, h.Personal, "parser:scenarios", "C:/r/planned/more.json", [],
            [S("r@scenario:audit")]);
        Assert.Equal(["r@scenario:read", "r@scenario:write"], await KeysAsync(200));

        Assert.Equal([nameof(IGraphService.ParsedSetNarrowedAsync)], recorder.Calls);
        await GenerationAsync(h, h.Personal);
        Assert.Equal(["r@scenario:audit", "r@scenario:read", "r@scenario:write"], await KeysAsync(200));
        Assert.Equal(2, recorder.Calls.Count(c => string.Equals(c, nameof(IGraphService.ParsedSetNarrowedAsync), StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Home_GeneratedAt_LatestGeneration()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await SeedTablesAsync(h, 3);
        await GenerationAsync(h, h.Personal);
        h.Db.Time.Advance(TimeSpan.FromHours(2));
        var latest = await GenerationAsync(h, h.Personal);
        h.Db.Time.Advance(TimeSpan.FromHours(1));
        await GenerationAsync(h, h.Work);

        var cards = await Service(h).HomeAsync(Personal(h), Ct);
        Assert.All(cards, c => Assert.Equal((latest.At, null), (c.GeneratedAt, c.Stale)));

        h.Db.Time.Advance(TimeSpan.FromHours(25));
        Assert.All(await Service(h).HomeAsync(Personal(h), Ct), c => Assert.Equal(AtlasCard.StaleAge, c.Stale));

        var read = h.Db.Time.GetUtcNow().AddHours(-1);
        var checkedService = Service(h, options: new AtlasViewOptions(
            LastRefreshRead: (orgs, _) => Task.FromResult<DateTimeOffset?>(orgs.Contains(h.Personal) ? read : null),
            Time: h.Db.Time));
        Assert.All(await checkedService.HomeAsync(Personal(h), Ct),
            c => Assert.Equal((read, null), (c.GeneratedAt, c.Stale)));
        Assert.All(await checkedService.HomeAsync(Scope(h.Work), Ct), c => Assert.Equal(AtlasCard.StaleAge, c.Stale));
        var older = Service(h,
            options: new AtlasViewOptions(
                LastRefreshRead: (_, _) => Task.FromResult<DateTimeOffset?>(latest.At.AddDays(-3)), Time: h.Db.Time));
        Assert.All(await older.HomeAsync(Personal(h), Ct), c => Assert.Equal(latest.At, c.GeneratedAt));
    }

    [Fact]
    public async Task Registrations_ViewOptions_OffModules_AndTheRefreshThatReadItsSources()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var at = h.Db.Time.GetUtcNow().AddHours(-2);
        var jobs = new ListedJobs(
            new JobView("atlas-refresh", "atlas-refresh", "0 30 3 * * ?", true, at, "ok", null),
            new JobView("index", "index", "0 0 * * * ?", true, at.AddHours(1), "ok", null));
        var sources = new AtlasSources(new AtlasOptions(new HarnessOptions(Path.GetTempPath()), new ProjectOptions(),
            h.Personal, []));
        var features = new HubFeatures(true, true, false, true);

        var reads = new ServiceCollection()
            .AddSingleton<IHubJobs>(jobs).AddSingleton(Provided(sources))
            .AddSingleton<IIndexer>(new Indexer(h.Graph, h.Ubt, sources.Parsers, [], [], sources.Snapshots))
            .BuildServiceProvider();
        var options = AtlasRegistrations.ViewOptions(reads, features);
        Assert.Equal(new Dictionary<string, string>(StringComparer.Ordinal) { ["Search"] = "Search:Enabled" }, options.OffModules);
        Assert.Equal(at, await options.LastRefreshRead!([h.Personal], Ct));
        Assert.Null(await options.LastRefreshRead!([h.Work], Ct));

        // a hub that does not: the runner skips with an "ok" outcome, which is no read
        var skips = new ServiceCollection().AddSingleton<IHubJobs>(jobs).BuildServiceProvider();
        Assert.Null(await AtlasRegistrations.ViewOptions(skips, features).LastRefreshRead!([h.Personal], Ct));

        var failed = new ServiceCollection()
            .AddSingleton<IHubJobs>(new ListedJobs(new JobView("atlas-refresh", "atlas-refresh", "0 30 3 * * ?", true,
                at, "failed: x", null)))
            .AddSingleton(Provided(sources))
            .AddSingleton<IIndexer>(new Indexer(h.Graph, h.Ubt, sources.Parsers, [], [], sources.Snapshots))
            .BuildServiceProvider();
        Assert.Null(await AtlasRegistrations.ViewOptions(failed, features).LastRefreshRead!([h.Personal], Ct));

        static AtlasSourcesProvider Provided(AtlasSources sources)
        {
            return new AtlasSourcesProvider(_ => Task.FromResult<AtlasSources?>(sources));
        }
    }

    [Fact]
    public async Task Search_SixPerView_TotalCounted()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await WriteAsync(h, h.Personal, Skills, "C:/home/skills/SKILL.md",
        [
            .. Enumerable.Range(1, 15).Select(i => new EdgeDraft(new NodeRef("skill", $"brew-{i:D2}"),
                EdgeKinds.Implements, new NodeRef("file", $"C:/home/skills/brew-{i:D2}.md")))
        ]);
        var nodes = await h.Graph.UpsertNodesAsync(h.Personal,
            [.. Enumerable.Range(1, 15).Select(i => new NodeDraft(new NodeRef("skill", $"brew-{i:D2}"), "brew"))],
            ChangeContext.Owner, Ct);

        var groups = await Service(h).SearchAsync("brew", Personal(h), Ct);

        var landscape = Assert.Single(groups);
        Assert.Equal((AtlasView.Landscape, 6, 15), (landscape.View, landscape.Hits.Count, landscape.Total));
        Assert.Equal(15, nodes.Count);
    }

    [Fact]
    public async Task Search_OriginsFilteredBeforeTheLimit()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        // 51 matches outside every view's origins, first by id (and by kind and key)
        await WriteAsync(h, h.Personal, "parser:paths", "C:/home/notes.md",
        [
            .. Enumerable.Range(1, 51).Select(i => new EdgeDraft(new NodeRef("file", "C:/home/notes.md"),
                EdgeKinds.Cites, new NodeRef("agent", $"aa/{i:D2}/kettle")))
        ]);
        await WriteAsync(h, h.Personal, Hooks, "C:/home/settings.json",
        [
            .. Enumerable.Range(1, 8).Select(i => new EdgeDraft(new NodeRef("hook", $"Stop:{i}"), EdgeKinds.Runs,
                new NodeRef("script", $"C:/home/zz-{i}/kettle")))
        ]);
        await WriteAsync(h, h.Personal, "parser:csproj", "C:/home/A/A.csproj",
        [
            new EdgeDraft(new NodeRef("solution-project", "C:/home/A/A.csproj"), EdgeKinds.References,
                new NodeRef("file", "C:/home/A/kettle")),
            new EdgeDraft(new NodeRef("solution-project", "C:/home/A/A.csproj"), EdgeKinds.References,
                new NodeRef("package", "Steam"))
        ]);

        var groups = await Service(h).SearchAsync("kettle", Personal(h), Ct);

        Assert.Equal([(AtlasView.Landscape, 6, 8), (AtlasView.Project, 1, 1), (AtlasView.Hooks, 6, 8)],
            groups.Select(g => (g.View, g.Hits.Count, g.Total)));
        Assert.All(groups.Where(g => g.View != AtlasView.Project).SelectMany(g => g.Hits),
            n => Assert.Equal("script", n.Ref.Kind));
    }

    [Fact]
    public async Task Search_OtherWorkOrg_NotReturnedNorCounted()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var globex = await h.Ubt.CreateOrgAsync("Globex", DataClass.Work, ChangeContext.Owner, Ct);
        await WriteAsync(h, h.Work, EfModel, "C:/acme/Model.cs",
            [new EdgeDraft(T("acme.ledger"), EdgeKinds.References, T("main.ledger"))]);
        await WriteAsync(h, globex, EfModel, "C:/globex/Model.cs",
        [
            .. Enumerable.Range(1, 4)
                .Select(i => new EdgeDraft(T($"g{i}.ledger"), EdgeKinds.References, T("gmain.ledger")))
        ]);

        var groups = await Service(h).SearchAsync("ledger", Scope(h.Personal, h.Work), Ct);

        var model = Assert.Single(groups);
        Assert.Equal(AtlasView.DataModel, model.View);
        Assert.Equal(["acme.ledger", "main.ledger"], model.Hits.Select(n => n.Ref.Key).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(2, model.Total);
    }
}
