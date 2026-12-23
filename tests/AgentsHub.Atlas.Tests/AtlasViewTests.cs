using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using AgentsHub.Atlas.Domain;
using AgentsHub.Core;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Ubt;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.Atlas.Tests;

public sealed partial class AtlasViewTests(CafeTree cafe) : IClassFixture<CafeTree>
{
    private const string EfModel = "parser:ef-model";
    private const string Skills = "parser:skills";
    private const string Hooks = "parser:settings-hooks";

    private static readonly JsonSerializerOptions Indented = new()
    { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly AdmitNodes All = (nodes, _) =>
        Task.FromResult<IReadOnlySet<long>>(nodes.Select(n => n.Id).ToHashSet());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NodeRef T(string key)
    {
        return new NodeRef(NodeKinds.Table, key);
    }

    private static Task<EdgeDiff> WriteAsync(AtlasTestHost h, long org, string origin, string source,
        IReadOnlyList<EdgeDraft> edges, IReadOnlyList<NodeAttrDraft>? attrs = null)
    {
        return h.Graph.ReplaceEdgesAsync(org, origin, source, edges, null, attrs ?? [], ChangeContext.Owner, Ct);
    }

    private static Task<AtlasGenerationView> GenerationAsync(AtlasTestHost h, long org)
    {
        return h.Generations.RecordAsync(
            new AtlasGenerationDraft(AtlasGeneration.ByPush, h.Db.Time.GetUtcNow(),
                new Dictionary<long, AtlasOrgCounts> { [org] = AtlasOrgCounts.Zero }, 0, 0),
            ChangeContext.Owner, Ct);
    }

    private static AtlasService Service(AtlasTestHost h, IGraphService? graph = null, IUbtService? ubt = null,
        AtlasViewOptions? options = null)
    {
        return new AtlasService(graph ?? h.Graph, ubt ?? h.Ubt, h.Generations,
            options ?? new AtlasViewOptions(Time: h.Db.Time));
    }

    private static AtlasScope Scope(params long[] orgs)
    {
        return new AtlasScope(orgs, All, "test");
    }

    private static AtlasScope Personal(AtlasTestHost h)
    {
        return Scope(h.Personal);
    }

    private async Task<AtlasSnapshot> PushCafeAsync(AtlasTestHost h)
    {
        var snapshot = cafe.SnapshotFor(h.Personal);
        var (result, _) = await h.Generations.IngestAsync(h.Graph, snapshot, 0, 0, ChangeContext.Owner, Ct);
        Assert.Empty(result.Errors);
        return snapshot;
    }

    /// <summary>Rows beside the Cafe push: modules differ only in how a value is spelled (stored JSON text: "1" is not 1), one project node per unit kind, a deployment probe's facts.</summary>
    private static async Task SeedUnitsAsync(AtlasTestHost h)
    {
        const string Model = "C:/units/Model.cs";
        string[] modules = ["\"Orders\"", "\"Orders\"", "\"1\"", "1", "1.5", "1.50", "null", "[1]"];
        await WriteAsync(h, h.Personal, EfModel, Model,
            [
                new EdgeDraft(T("u_0"), EdgeKinds.References, T("u_1"), Line: 4,
                    Attrs: """{"refs":[{"column":"U1Id","soft":false}]}""")
            ],
            [
                .. modules.Select((m, i) => new NodeAttrDraft(T($"u_{i}"),
                    $$"""{"columns":[{"name":"Id","type":"long","key":"pk"}],"module":{{m}}}""", 10 + i))
            ]);
        await WriteAsync(h, h.Personal, "parser:csproj", "C:/units/Units.csproj",
        [
            new EdgeDraft(new NodeRef(NodeKinds.SolutionProject, "C:/units/Units.csproj"), EdgeKinds.References,
                new NodeRef(NodeKinds.Repo, "C:/units")),
            new EdgeDraft(new NodeRef(NodeKinds.Container, "units:hub"), EdgeKinds.Implements,
                new NodeRef(NodeKinds.Component, "units:hub/Atlas")),
            new EdgeDraft(new NodeRef(NodeKinds.Container, "units:hub"), EdgeKinds.Implements,
                new NodeRef(NodeKinds.Component, "units:hub/Graph"))
        ], [new NodeAttrDraft(new NodeRef(NodeKinds.Container, "units:hub"), """{"role":"process"}""")]);
        await WriteAsync(h, h.Personal, "parser:deploy-probe", "probe:units-pc",
            [
                new EdgeDraft(new NodeRef(NodeKinds.Service, "AgentsHub"), EdgeKinds.References,
                    new NodeRef(NodeKinds.Account, "NT SERVICE\\AgentsHub")),
                new EdgeDraft(new NodeRef(NodeKinds.Service, "AgentsHub"), EdgeKinds.References,
                    new NodeRef(NodeKinds.Directory, "C:/ProgramData/AgentsHub"),
                    Attrs: """{"access":"M","quiet":true}""")
            ],
            [
                new NodeAttrDraft(new NodeRef(NodeKinds.Service, "AgentsHub"),
                    """{"state":"observed","declared":{"start":"auto"}}""")
            ]);
    }

    private static async Task<(ParsedSet Set, ParsedSetCounts Counts)> ScenarioSetAsync(AtlasTestHost h)
    {
        const string Origin = "parser:units-scenarios";
        await WriteAsync(h, h.Personal, Origin, "C:/units/scenarios.json",
            [
                new EdgeDraft(new NodeRef(NodeKinds.Scenario, "push"), EdgeKinds.Names,
                    new NodeRef(NodeKinds.Scenario, "refresh"))
            ],
            [
                new NodeAttrDraft(new NodeRef(NodeKinds.Scenario, "push"),
                    """{"name":"push","steps":[{"n":1},{"n":2},{"n":3}]}"""),
                new NodeAttrDraft(new NodeRef(NodeKinds.Scenario, "refresh"),
                    """{"name":"refresh","steps":[{"n":1},{"n":2}]}"""),
                new NodeAttrDraft(new NodeRef(NodeKinds.Scenario, "empty"), """{"name":"empty","steps":{}}""")
            ]);
        var kinds = AtlasViews.Def(AtlasView.Dynamic).NodeKinds;
        return (
            await h.Graph.ParsedSetAsync([Origin], kinds, [h.Personal], AtlasViews.NodeCap, AtlasViews.EdgeCap, Ct,
                All),
            await h.Graph.ParsedSetCountsAsync([Origin], kinds, [h.Personal], AtlasViews.NodeCap, AtlasViews.EdgeCap,
                AtlasViews.Fields(AtlasView.Dynamic), Ct, All));
    }

    /// <summary>
    ///     The nodes and edges the snapshot's slots of <paramref name="origins" /> hold, as the store keeps them (an edge once
    ///     per
    ///     slot, a node once).
    /// </summary>
    private static (HashSet<NodeRef> Nodes, int Edges) SnapshotOf(AtlasSnapshot snapshot,
        IReadOnlyCollection<string> origins, IReadOnlyList<string>? kinds = null)
    {
        var slots = snapshot.Slots.Where(s => origins.Contains(s.Origin, StringComparer.Ordinal)).ToList();

        bool Wanted(NodeRef r)
        {
            return kinds is null || kinds.Contains(r.Kind, StringComparer.Ordinal);
        }

        var edges = slots.SelectMany(s =>
            s.Edges.DistinctBy(e => (e.From, e.Kind, e.To)).Where(e => Wanted(e.From) && Wanted(e.To))).ToList();
        var nodes = edges.SelectMany(e => new[] { e.From, e.To })
            .Concat(slots.SelectMany(s => (s.Attrs ?? []).Select(a => a.Node)).Where(Wanted)).ToHashSet();
        return (nodes, edges.Count);
    }

    [Fact]
    public void Views_EightDefinitions_OriginsKnownToIngest()
    {
        Assert.Equal(Enum.GetValues<AtlasView>(), AtlasViews.All.Select(d => d.View));
        foreach (var def in AtlasViews.All)
        {
            Assert.All(def.Origins, o => Assert.Contains(o, AtlasIngest.Origins));
            // explicit kinds, none of them one the fact filter decides (the home cache counts on it)
            Assert.NotNull(def.NodeKinds);
            Assert.All(def.NodeKinds, k => Assert.Contains(k, AtlasIngest.NodeKinds));
            Assert.DoesNotContain(def.NodeKinds, k => k is NodeKinds.Fact or NodeKinds.Task or NodeKinds.Card);
            Assert.All(def.EdgeKinds, k => Assert.Contains(k, AtlasIngest.EdgeKinds));
        }
    }

    [Fact]
    public async Task View_Landscape_EqualsHarnessEdges()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var snapshot = await PushCafeAsync(h);
        var def = AtlasViews.Def(AtlasView.Landscape);

        var set = await Service(h).ViewAsync(AtlasView.Landscape, Personal(h), null, Ct);

        var (nodes, edges) = SnapshotOf(snapshot, def.Origins, def.NodeKinds);
        Assert.True(edges > 10, $"the Cafe harness has edges: {edges}");
        Assert.Equal(nodes.Select(n => n.ToString()).Order(StringComparer.Ordinal).ToList(),
            set.Nodes.Select(n => n.Node.Ref.ToString()).Order(StringComparer.Ordinal).ToList());
        Assert.Equal((edges, edges, false, false), (set.Edges.Count, set.EdgesTotal, set.NodesCapped, set.EdgesCapped));
        Assert.All(set.Edges, e => Assert.Contains(e.Edge.Origin, def.Origins, StringComparer.Ordinal));
        Assert.NotNull(set.Generation);
    }

    [Fact]
    public async Task View_DataModel_TablesEqualSnapshot()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var snapshot = await PushCafeAsync(h);

        var set = await Service(h).ViewAsync(AtlasView.DataModel, Personal(h), null, Ct);

        var tables = SnapshotOf(snapshot, [EfModel]).Nodes.Where(n => string.Equals(n.Kind, NodeKinds.Table, StringComparison.Ordinal))
            .Select(n => n.ToString()).Order(StringComparer.Ordinal).ToList();
        Assert.NotEmpty(tables);
        Assert.Equal(tables,
            set.Nodes.Where(n => string.Equals(n.Node.Ref.Kind, NodeKinds.Table, StringComparison.Ordinal)).Select(n => n.Node.Ref.ToString())
                .Order(StringComparer.Ordinal).ToList());
        Assert.All(set.Nodes, n => Assert.Contains(n.Node.Ref.Kind, AtlasViews.Def(AtlasView.DataModel).NodeKinds!, StringComparer.Ordinal));
    }

    [Fact]
    public async Task View_Decisions_EqualSpecItems()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await PushCafeAsync(h);
        var spec = await File.ReadAllLinesAsync(Path.Combine(cafe.Repo, "docs", "spec.md"), Ct);
        var under = spec.SkipWhile(l => !string.Equals(l, "## Decisions", StringComparison.Ordinal)).Skip(1)
            .TakeWhile(l => !l.StartsWith("## ", StringComparison.Ordinal))
            .Where(l => l.Length > 2 && char.IsAsciiDigit(l[0]) && l.Contains(". ", StringComparison.Ordinal))
            .Select(l => "Q" + l[..l.IndexOf('.', StringComparison.Ordinal)]).ToList();

        var set = await Service(h).ViewAsync(AtlasView.Decisions, Personal(h), null, Ct);

        var defined = set.Edges.Where(e =>
                string.Equals(e.Edge.Kind, EdgeKinds.Implements, StringComparison.Ordinal) &&
                e.Edge.From.Key.EndsWith("/docs/spec.md", StringComparison.Ordinal))
            .Select(e => e.Edge.To.Key[(e.Edge.To.Key.LastIndexOf('@') + 1)..]).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["Q1", "Q2", "Q3"], under);
        Assert.Equal(under, defined);
        Assert.Equal(under.Count,
            set.Nodes.Count(n =>
                string.Equals(n.Node.Ref.Kind, NodeKinds.Decision, StringComparison.Ordinal) &&
                under.Any(q => n.Node.Ref.Key.EndsWith("@" + q, StringComparison.Ordinal))));
    }

    [Fact]
    public async Task Units_DataModelReferences_TableToTableOnly_TheContextsEdgeToItsSnapshotIsNone()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var context = new NodeRef(NodeKinds.File, "C:/home/ShopDbContext.cs");
        var snapshot = new NodeRef(NodeKinds.File, "C:/home/Migrations/ShopDbContextModelSnapshot.cs");
        await WriteAsync(h, h.Personal, EfModel, "C:/home/Model.cs",
        [
            new EdgeDraft(T("p_Order"), EdgeKinds.References, T("p_Customer")),
            new EdgeDraft(context, EdgeKinds.References,
                snapshot),
            new EdgeDraft(snapshot, EdgeKinds.Implements, T("p_Order")),
            new EdgeDraft(snapshot, EdgeKinds.Implements, T("p_Customer"))
        ], [new NodeAttrDraft(T("p_Order"), """{"module":"Orders"}""")]);
        await GenerationAsync(h, h.Personal);
        var service = Service(h);

        var set = await service.ViewAsync(AtlasView.DataModel, Personal(h), null, Ct);
        var card = (await service.HomeAsync(Personal(h), Ct)).Single(c => c.View == AtlasView.DataModel);

        var drawn = set.Edges.Count(e =>
            string.Equals(e.Edge.Kind, EdgeKinds.References, StringComparison.Ordinal) && string.Equals(e.Edge.From.Kind, NodeKinds.Table, StringComparison.Ordinal) &&
            string.Equals(e.Edge.To.Kind, NodeKinds.Table, StringComparison.Ordinal));
        Assert.Equal((1, 2), (drawn, set.Edges.Count(e => string.Equals(e.Edge.Kind, EdgeKinds.References, StringComparison.Ordinal))));
        Assert.Equal([new AtlasUnit("tables", 2), new AtlasUnit("modules", 1), new AtlasUnit("references", drawn)],
            card.Units);
        Assert.Equal(card.Units, AtlasViews.Units(AtlasView.DataModel, AtlasViews.InputsOf(set)));
    }

    [Fact]
    public async Task View_WorkRepo_NotInPersonalScope()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await WriteAsync(h, h.Personal, EfModel, "C:/home/Model.cs",
            [new EdgeDraft(T("p_Order"), EdgeKinds.References, T("p_Customer"))],
            [new NodeAttrDraft(T("p_Order"), """{"module":"Orders"}""")]);
        await WriteAsync(h, h.Work, EfModel, "C:/acme/Model.cs", [
            new EdgeDraft(T("w_Invoice"), EdgeKinds.References, T("w_Client")),
            new EdgeDraft(T("w_Invoice"), EdgeKinds.References, T("p_Customer")),
            new EdgeDraft(T("p_Order"), EdgeKinds.References, T("p_Customer"))
        ], [new NodeAttrDraft(T("w_Invoice"), """{"module":"Billing"}""")]);
        await GenerationAsync(h, h.Personal);
        var service = Service(h);

        var personal = await service.ViewAsync(AtlasView.DataModel, Personal(h), null, Ct);
        var both = await service.ViewAsync(AtlasView.DataModel, Scope(h.Personal, h.Work), null, Ct);
        var card = (await service.HomeAsync(Personal(h), Ct)).Single(c => c.View == AtlasView.DataModel);

        Assert.Equal(["table:p_Customer", "table:p_Order"], personal.Nodes.Select(n => n.Node.Ref.ToString()).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal((1, 1),
            (personal.Edges.Count, personal.EdgesTotal));
        Assert.Equal([new AtlasUnit("tables", 2), new AtlasUnit("modules", 1), new AtlasUnit("references", 1)],
            card.Units);
        Assert.Equal(4, both.Nodes.Count);
        Assert.Equal(4, both.EdgesTotal);
        Assert.Empty(await service.SearchAsync("w_Invoice", Personal(h), Ct));
        Assert.Null(await service.NodeAsync(AtlasView.DataModel, T("w_Invoice"), Personal(h), null, null, 100, Ct));
    }

    private static (T Proxy, OrgsRecorder Recorder) Recording<T>(T inner) where T : class
    {
        var proxy = DispatchProxy.Create<T, OrgsRecorder>();
        var recorder = (OrgsRecorder)(object)proxy;
        recorder.Inner = inner;
        return (proxy, recorder);
    }

    [Fact]
    public async Task EveryRead_UsesGraphScopes()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await h.Ubt.CreateProjectAsync(h.Personal, "DM", "Sandbox", ChangeContext.Owner, Ct);
        await h.Ubt.CreateProjectAsync(h.Work, "WK", "Work", ChangeContext.Owner, Ct);
        await WriteAsync(h, h.Personal, Hooks, "C:/home/settings.json",
            [new EdgeDraft(new NodeRef("hook", "Stop:x"), EdgeKinds.Runs, new NodeRef("script", "C:/home/run.js"))]);
        await WriteAsync(h, h.Work, Hooks, "C:/acme/settings.json",
            [new EdgeDraft(new NodeRef("hook", "Stop:w"), EdgeKinds.Runs, new NodeRef("script", "C:/acme/run.js"))]);
        await GenerationAsync(h, h.Personal);
        await GenerationAsync(h, h.Work);

        foreach (var (project, org) in new (string?, string?)[]
                     { (null, null), ("DM", null), ("WK", null), (null, GraphScopes.WorkWord) })
        {
            var scope = await GraphScopes.AtlasScopeAsync(h.Ubt, null, project, org, Ct);
            var expected =
                (await GraphScopes.VisibleOrgsAsync(h.Ubt, await GraphScopes.ScopeOfAsync(h.Ubt, project, org, Ct), Ct))
                .Distinct().Order().ToArray();
            Assert.Equal(expected, scope.Orgs.Distinct().Order());
            var (graph, graphSeen) = Recording<IGraphService>(h.Graph);
            var (ubt, ubtSeen) = Recording(h.Ubt);
            var service = Service(h, graph, ubt);
            var hook = expected.Contains(h.Personal) ? "Stop:x" : "Stop:w";

            await service.HomeAsync(scope, Ct);
            await service.ViewAsync(AtlasView.Hooks, scope, null, Ct);
            Assert.NotEmpty(await service.SearchAsync("run.js", scope, Ct));
            Assert.NotNull(await service.NodeAsync(AtlasView.Hooks, new NodeRef("hook", hook), scope, null, null, 100,
                Ct));
            var generations = await service.GenerationsAsync(scope.Orgs, null, 10, Ct);

            var seen = graphSeen.Seen.Concat(ubtSeen.Seen).ToList();
            foreach (var read in new[]
                     {
                         nameof(IGraphService.ParsedSetCountsNarrowedAsync),
                         nameof(IGraphService.ParsedSetNarrowedAsync), nameof(IGraphService.CountNodesNarrowedAsync),
                         nameof(IGraphService.FindNodesNarrowedAsync), nameof(IGraphService.NodeEdgesNarrowedAsync),
                         nameof(IGraphService.NodeSourcesNarrowedAsync),
                         nameof(IGraphService.SourcesChangedAsync), nameof(IGraphService.SlotSourcesChangedAsync),
                         nameof(IUbtService.RepoProjectsAsync)
                     })
                Assert.Contains(seen, s => string.Equals(s.Method, read, StringComparison.Ordinal));
            Assert.All(seen, s => Assert.Equal(expected, s.Orgs));
            Assert.Equal((await h.Generations.PageAsync(expected, null, 10, Ct)).Items, generations.Items);
        }
    }

    [Fact]
    public async Task FactFilter_RefusesANode_GoneFromViewCardSearchAndDetail()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await WriteAsync(h, h.Personal, EfModel, "C:/home/Model.cs",
        [
            new EdgeDraft(T("a.ledger"), EdgeKinds.References, T("b.ledger")),
            new EdgeDraft(T("a.ledger"), EdgeKinds.References, T("c.ledger"))
        ]);
        await GenerationAsync(h, h.Personal);
        var refused = (await h.Graph.NodeAsync(T("c.ledger"), Ct))!.Id;
        AdmitNodes filter = (nodes, _) =>
            Task.FromResult<IReadOnlySet<long>>(nodes.Select(n => n.Id).Where(id => id != refused).ToHashSet());
        var scope = new AtlasScope([h.Personal], filter, "filtered");
        var service = Service(h);

        var set = await service.ViewAsync(AtlasView.DataModel, scope, null, Ct);
        var card = (await service.HomeAsync(scope, Ct)).Single(c => c.View == AtlasView.DataModel);
        var hits = Assert.Single(await service.SearchAsync("ledger", scope, Ct));

        Assert.Equal(["a.ledger", "b.ledger"], set.Nodes.Select(n => n.Node.Ref.Key).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal((1, 1), (set.Edges.Count, set.EdgesTotal));
        Assert.Equal([new AtlasUnit("tables", 2), new AtlasUnit("modules", 0), new AtlasUnit("references", 1)],
            card.Units);
        Assert.Equal((2, 2), (hits.Hits.Count, hits.Total));
        Assert.Null(await service.NodeAsync(AtlasView.DataModel, T("c.ledger"), scope, null, null, 100, Ct));
        Assert.Equal(1,
            (await service.NodeAsync(AtlasView.DataModel, T("a.ledger"), scope, null, null, 100, Ct))!.Edges.Total);
        Assert.Equal(3,
            (await service.HomeAsync(Personal(h), Ct)).Single(c => c.View == AtlasView.DataModel).Units[0].Count);
    }

    private static Task SeedTablesAsync(AtlasTestHost h, int count)
    {
        return WriteAsync(h, h.Personal, EfModel, "C:/home/Big.cs",
            [new EdgeDraft(T("t0001"), EdgeKinds.References, T("t0002"))],
            [
                .. Enumerable.Range(1, count)
                    .Select(i => new NodeAttrDraft(T($"t{i:D4}"), $$"""{"module":"m{{i % 7}}"}"""))
            ]);
    }

    [Fact]
    public async Task View_Caps_2000Nodes_Said()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await SeedTablesAsync(h, 2100);

        var set = await Service(h).ViewAsync(AtlasView.DataModel, Personal(h), null, Ct);

        Assert.True(set.NodesCapped);
        Assert.Equal(AtlasViews.NodeCap, set.Nodes.Count);
        Assert.Equal("t2000", set.Nodes.Select(n => n.Node.Ref.Key).Max(StringComparer.Ordinal));
        Assert.Equal((1, 1, false), (set.Edges.Count, set.EdgesTotal, set.EdgesCapped));
    }
}
