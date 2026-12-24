using System.Text.Json.Nodes;
using AgentsHub.Atlas;
using AgentsHub.Atlas.Domain;
using AgentsHub.Core;
using AgentsHub.Core.Queue;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Storage;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The pipe's <c>AtlasHome</c> and <c>AtlasView</c> give what the site's reads give, scope for scope.</summary>
public sealed class AtlasViewRpcTests
{
    private const string EfModel = "parser:ef-model";

    private const string ViewQuery =
        "query($v: AtlasViewId!, $s: GraphScopeInput, $at: DateTime) { atlasView(view: $v, scope: $s, asOf: $at) { view nodes { "
        + "ref kind key label work unresolved attrs { origin sourcePath line json } sourcePath line projectKeys } edges { id from to kind origin sourcePath "
        + "line attrs work } nodesCapped edgesCapped edgesTotal attrsCapped generation { id } asOf } }";

    private const string HomeQuery =
        "query($s: GraphScopeInput) { atlasHome(scope: $s) { views { view units { unit count } capped stale } generation { id slots } } }";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NodeRef T(string key)
    {
        return new NodeRef(NodeKinds.Table, key);
    }

    private static MemoryGrpcService Memory(GraphHub g)
    {
        return g.Hub.App.Services.GetRequiredService<MemoryGrpcService>();
    }

    private static ServerCallContext Call()
    {
        return new ReplayCallContext("test", Ct);
    }

    private static Task<EdgeDiff> TablesAsync(GraphHub g, long org, string slot,
        IReadOnlyList<(string From, string To)> edges, IReadOnlyList<NodeAttrDraft>? attrs = null)
    {
        return g.Graph.ReplaceEdgesAsync(org, EfModel, "C:/cafe/" + slot, [
            .. edges.Select(e => new EdgeDraft(T(e.From), EdgeKinds.References, T(e.To), 1, 5)
            )
        ], null, attrs ?? [], ChangeContext.Owner, Ct);
    }

    private static JsonNode Data(JsonNode? body, string field)
    {
        Assert.Null(body?["errors"]);
        return body!["data"]![field]!;
    }

    private static AtlasScopeArgs Args(string? project, string? org, bool all = false)
    {
        return new AtlasScopeArgs { Project = project ?? "", Org = org ?? "", AllProjects = all };
    }

    [Fact]
    public async Task AtlasView_EveryToolbarScope_TheSiteSet()
    {
        await using var g = await GraphHub.StartAsync();
        await TablesAsync(g, g.Personal, "p.cs", [("p_a", "p_b")],
            [new NodeAttrDraft(T("p_a"), """{"module":"Core"}""", 3)]);
        await TablesAsync(g, g.Work, "w.cs", [("w_a", "w_b")]);
        await TablesAsync(g, g.Personal, "x.cs",
            [("p_a", "w_a")]); // a personal edge to a work table is work-class where the scope sees it
        using var site = await SiteSession.SignInAsync(g.Hub);

        foreach (var (project, org, scopeName) in new (string?, string?, string)[]
                 {
                     (null, null, "all projects"), ("DM", null, "project DM"), ("WK", null, "project WK"),
                     (null, "WORK", "org WORK")
                 })
        {
            var expected = Data(await site.QueryAsync(ViewQuery, new { v = "DATA_MODEL", s = new { project, org } }),
                "atlasView");
            var reply = await Memory(g)
                .AtlasView(
                    new AtlasViewRequest
                    {
                        Envelope = new Envelope(), View = "data-model",
                        Scope = Args(project, org, project is null && org is null)
                    }, Call());

            Assert.Equal(scopeName, reply.Scope);
            Assert.Equal(
                expected["nodes"]!.AsArray().Select(n => (n!["ref"]!.GetValue<string>(), n["work"]!.GetValue<bool>())),
                reply.Nodes.Select(n => (n.Ref, n.Work)));
            Assert.Equal(expected["edges"]!.AsArray().Select(e => (e!["id"]!.GetValue<string>(),
                    e["from"]!.GetValue<string>(), e["to"]!.GetValue<string>(), e["work"]!.GetValue<bool>(),
                    e["line"]?.GetValue<int>())),
                reply.Edges.Select(e => (e.Id, e.From, e.To, e.Work, e.HasLine ? e.Line : (int?)null)));
            Assert.Equal(expected["edgesTotal"]!.GetValue<int>(), reply.EdgesTotal);
            Assert.Equal(
                expected["nodes"]!.AsArray()
                    .SelectMany(n => n!["attrs"]!.AsArray().Select(a => a!["json"]!.GetValue<string>())),
                reply.Nodes.SelectMany(n => n.Attrs.Select(a => a.Json)));
            // a work table only where the scope sees the work organisation
            Assert.Equal(project == "WK" || org == "WORK", reply.Nodes.Any(n => n.Key.StartsWith('w')));
        }
    }

    [Fact]
    public async Task AtlasView_NoScopeNamed_TheCwdsProject_ElseAllProjects()
    {
        await using var g = await GraphHub.StartAsync();
        await TablesAsync(g, g.Work, "w.cs", [("w_a", "w_b")]);

        // no cwd: no project - All projects, the personal organisations only
        var none = await Memory(g)
            .AtlasView(new AtlasViewRequest { Envelope = new Envelope(), View = "data-model" }, Call());
        Assert.Equal(("all projects", 0), (none.Scope, none.Nodes.Count));
        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            Memory(g).AtlasView(
                new AtlasViewRequest { Envelope = new Envelope(), View = "data-model", Scope = Args("WK", null, true) },
                Call()));
        Assert.Contains("All projects names no project", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AtlasView_UnknownView_RefusedWithTheEight()
    {
        await using var g = await GraphHub.StartAsync();
        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            Memory(g).AtlasView(new AtlasViewRequest { Envelope = new Envelope(), View = "DataModel" }, Call()));
        Assert.Equal(
            "atlas view 'DataModel' is not known: landscape, project, dynamic, deployment, data-model, matrix, decisions, hooks",
            refused.Message);
    }

    [Fact]
    public async Task AtlasView_AsOfBeforeEverything_EmptyNoGeneration()
    {
        await using var g = await GraphHub.StartAsync();
        var before = g.Tick();
        await TablesAsync(g, g.Personal, "p.cs", [("p_a", "p_b")]);

        var then = await Memory(g)
            .AtlasView(
                new AtlasViewRequest
                { Envelope = new Envelope(), View = "data-model", AsOfUnixMs = before.ToUnixTimeMilliseconds() },
                Call());
        var now = await Memory(g)
            .AtlasView(new AtlasViewRequest { Envelope = new Envelope(), View = "data-model" }, Call());

        Assert.Equal((0, 0, (AtlasGenerationInfo?)null, before.ToUnixTimeMilliseconds()),
            (then.Nodes.Count, then.Edges.Count, then.Generation, then.AsOfUnixMs));
        Assert.Equal((2, false), (now.Nodes.Count, now.HasAsOfUnixMs)); // positive control
    }

    [Fact]
    public async Task AtlasHome_TheSitesCards_KebabIds()
    {
        await using var g = await GraphHub.StartAsync();
        await TablesAsync(g, g.Personal, "Model.cs", [("ord_Order", "ord_Customer")],
            [new NodeAttrDraft(T("ord_Order"), """{"module":"Core"}""")]);
        var empty = await Memory(g).AtlasHome(new AtlasHomeRequest { Envelope = new Envelope() }, Call());
        Assert.Null(empty.Generation); // no generation yet: said by its absence, the cards still counted
        var generation = await g.Hub.App.Services.GetRequiredService<AtlasGenerations>().RecordAsync(
            new AtlasGenerationDraft(AtlasGeneration.ByPush, g.Hub.Time.GetUtcNow(),
                new Dictionary<long, AtlasOrgCounts> { [g.Personal] = new(1, 2, 0, 0, 0) }, 0, 0), ChangeContext.Owner,
            Ct);
        using var site = await SiteSession.SignInAsync(g.Hub);

        var expected = Data(await site.QueryAsync(HomeQuery, new { }), "atlasHome");
        var home = await Memory(g).AtlasHome(new AtlasHomeRequest { Envelope = new Envelope() }, Call());

        Assert.Equal(["landscape", "project", "dynamic", "deployment", "data-model", "matrix", "decisions", "hooks"],
            home.Views.Select(v => v.View));
        Assert.Equal(
            expected["views"]!.AsArray().Select(v =>
                string.Join(",", v!["units"]!.AsArray().Select(u => $"{u!["unit"]}={u["count"]}"))),
            home.Views.Select(v => string.Join(",", v.Units.Select(u => $"{u.Unit}={u.Count}"))));
        Assert.Equal([("tables", 2), ("modules", 1), ("references", 1)],
            home.Views[4].Units.Select(u => (u.Unit, u.Count)));
        Assert.Equal((generation.Id, 1, "all projects"), (home.Generation.Id, home.Generation.Slots, home.Scope));
    }
}
