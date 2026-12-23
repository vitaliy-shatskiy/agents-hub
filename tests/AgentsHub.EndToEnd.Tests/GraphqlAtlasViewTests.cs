using System.Text;
using AgentsHub.Atlas;
using AgentsHub.Atlas.Domain;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlAtlasKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Each test runs a hub of its own: they read every personal organisation or move the clock.</summary>
public sealed class GraphqlAtlasViewTests
{
    [Fact]
    public async Task AtlasView_Landscape_EqualsService()
    {
        await using var g = await GraphHub.StartAsync();
        await g.Graph.ReplaceEdgesAsync(g.Personal, "parser:skills", "C:/home/skills/brew/SKILL.md",
            [
                new EdgeDraft(new NodeRef(NodeKinds.Skill, "brew"), EdgeKinds.References,
                    new NodeRef(NodeKinds.File, "C:/home/skills/brew/run.ps1"), 1, 7)
            ],
            ChangeContext.Owner, Ct);
        await g.Graph.ReplaceEdgesAsync(g.Work, "parser:skills", "C:/work/skills/deploy/SKILL.md",
            [
                new EdgeDraft(new NodeRef(NodeKinds.Skill, "deploy"), EdgeKinds.References,
                    new NodeRef(NodeKinds.File, "C:/work/skills/deploy/go.ps1"))
            ],
            ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(g.Hub);

        var view = Data(await site.QueryAsync(ViewQuery, new { v = "LANDSCAPE" }), "atlasView");
        var service = await AtlasOf(g).ViewAsync(AtlasView.Landscape, await ScopeAsync(g), null, Ct);

        Assert.Equal(service.Nodes.Select(n => n.Node.Ref.ToString()), Refs(view["nodes"]), StringComparer.Ordinal);
        Assert.Equal(["skill:brew", "file:C:/home/skills/brew/run.ps1"], Refs(view["nodes"]));
        var edge = Assert.Single(view["edges"]!.AsArray())!;
        Assert.Equal(("skill:brew", "file:C:/home/skills/brew/run.ps1", 7, false), (edge["from"]!.GetValue<string>(),
            edge["to"]!.GetValue<string>(),
            edge["line"]!.GetValue<int>(), edge["work"]!.GetValue<bool>()));
        Assert.Equal(service.Edges.Single().Edge.Id, Decoded(edge["id"]!.GetValue<string>()));
        Assert.StartsWith("AtlasEdge:",
            Encoding.UTF8.GetString(Convert.FromBase64String(edge["id"]!.GetValue<string>())),
            StringComparison.Ordinal);
        Assert.Equal((service.EdgesTotal, false, false),
            (view["edgesTotal"]!.GetValue<int>(), view["nodesCapped"]!.GetValue<bool>(),
                view["attrsCapped"]!.GetValue<bool>()));
        Assert.Null(view["asOf"]);
    }

    [Fact]
    public async Task AtlasView_AsOf_EqualsSetAt()
    {
        await using var g = await GraphHub.StartAsync();
        await TablesAsync(g, g.Personal, "Model.cs", [("ord_Order", "ord_Customer")],
            [new NodeAttrDraft(T("ord_Order"), """{"module":"Core"}""", 3)]);
        var t0 = g.Tick();
        await TablesAsync(g, g.Personal, "Model.cs", [("ord_Order", "ord_Line")],
            [new NodeAttrDraft(T("ord_Order"), """{"module":"Orders"}""", 4)]);
        using var site = await SiteSession.SignInAsync(g.Hub);

        var then = Data(await site.QueryAsync(ViewQuery, new { v = "DATA_MODEL", at = t0 }), "atlasView");
        var now = Data(await site.QueryAsync(ViewQuery, new { v = "DATA_MODEL" }), "atlasView");
        var set = await g.Graph.ParsedSetAtAsync([EfModel], AtlasViews.Def(AtlasView.DataModel).NodeKinds,
            (await ScopeAsync(g)).Orgs, t0, 2000, 6000, Ct);

        Assert.Equal(set.Nodes.Select(n => n.Node.Ref.ToString()), Refs(then["nodes"]), StringComparer.Ordinal);
        Assert.Equal(["table:ord_Order", "table:ord_Customer"], Refs(then["nodes"]));
        Assert.Equal("""{"module":"Core"}""", then["nodes"]![0]!["attrs"]![0]!["json"]!.GetValue<string>());
        Assert.Equal(t0, Instant(then["asOf"]));
        Assert.Equal(["table:ord_Line", "table:ord_Order"],
            Refs(now["nodes"]).Order(StringComparer.Ordinal), StringComparer.Ordinal); // positive control: the customer left with its edge
        Assert.Equal("""{"module":"Orders"}""",
            now["nodes"]!.AsArray().Single(n => string.Equals(n!["key"]!.GetValue<string>(), "ord_Order", StringComparison.Ordinal))!["attrs"]![0]!["json"]!
                .GetValue<string>(), StringComparer.Ordinal);
    }

    /// <summary>The four toolbar scopes give the organisations graphNode gives for the same scope.</summary>
    [Fact]
    public async Task AtlasView_ScopeFromToolbar()
    {
        await using var g = await GraphHub.StartAsync();
        await TablesAsync(g, g.Personal, "p.cs", [("p_a", "p_b")]);
        await TablesAsync(g, g.Work, "w.cs", [("w_a", "w_b")]);
        using var site = await SiteSession.SignInAsync(g.Hub);

        foreach (var (scope, expected) in new (object? Scope, string[] Refs)[]
                 {
                     (null, ["table:p_a", "table:p_b"]),
                     (new { project = "DM" }, ["table:p_a", "table:p_b"]),
                     (new { project = "WK" }, ["table:p_a", "table:p_b", "table:w_a", "table:w_b"]),
                     (new { org = "WORK" }, ["table:w_a", "table:w_b"])
                 })
        {
            var view = Data(await site.QueryAsync(ViewQuery, new { v = "DATA_MODEL", s = scope }), "atlasView");
            Assert.Equal(expected, Refs(view["nodes"]).Order(StringComparer.Ordinal), StringComparer.Ordinal);
            Assert.All(view["nodes"]!.AsArray(),
                n => Assert.Equal(n!["key"]!.GetValue<string>().StartsWith('w'), n["work"]!.GetValue<bool>()));
            // the explorer's read of the same scope sees the same organisations
            foreach (var r in new[] { "table:p_a", "table:w_a" })
                Assert.Equal(expected.Contains(r),
                    (await site.QueryAsync(GraphNodeQuery, new { r, s = scope }))!["data"]!["graphNode"] is not null);
            Assert.Equal(expected.Length / 2, view["edgesTotal"]!.GetValue<int>());
        }
    }

    [Fact]
    public async Task AtlasView_2000Nodes_PassesCost()
    {
        await using var g = await GraphHub.StartAsync();
        await TablesAsync(g, g.Personal, "Big.cs", [.. Enumerable.Range(0, 1050).Select(i => ($"t{i:D4}", $"u{i:D4}"))],
        [
            .. Enumerable.Range(0, 2100).Select(i =>
                new NodeAttrDraft(T($"x{i:D4}"), """{"module":"Big","columns":[{"name":"Id"}]}"""))
        ]);
        using var site = await SiteSession.SignInAsync(g.Hub);

        var view = Data(await site.QueryAsync(ViewQuery, new { v = "DATA_MODEL" }), "atlasView");

        Assert.Equal((2000, true), (view["nodes"]!.AsArray().Count, view["nodesCapped"]!.GetValue<bool>()));
        Assert.Equal(1050, view["edgesTotal"]!.GetValue<int>());
    }

    [Fact]
    public async Task AtlasSearch_SixPerViewWithTotals()
    {
        await using var g = await GraphHub.StartAsync();
        await TablesAsync(g, g.Personal, "Orders.cs", [],
            [.. Enumerable.Range(1, 15).Select(i => new NodeAttrDraft(T($"ord_Orders{i}"), "{}"))]);
        await TablesAsync(g, g.Work, "W.cs", [], [new NodeAttrDraft(T("wk_Orders"), "{}")]);
        await g.NodesAsync(g.Personal, [.. Enumerable.Range(1, 15).Select(i => ($"table:ord_Orders{i}", "Orders"))]);
        await g.NodesAsync(g.Work, ("table:wk_Orders", "Orders"));
        using var site = await SiteSession.SignInAsync(g.Hub);

        var groups = Data(await site.QueryAsync(SearchQuery, new { t = "Orders" }), "atlasSearch").AsArray();
        var work = Data(await site.QueryAsync(SearchQuery, new { t = "Orders", s = new { project = "WK" } }),
            "atlasSearch").AsArray();

        var group = Assert.Single(groups)!;
        Assert.Equal(("DATA_MODEL", 15, 6),
            (group["view"]!.GetValue<string>(), group["total"]!.GetValue<int>(), group["hits"]!.AsArray().Count));
        Assert.DoesNotContain("table:wk_Orders", Refs(group["hits"]), StringComparer.Ordinal);
        Assert.Equal(16,
            Assert.Single(work)!["total"]!.GetValue<int>()); // positive control: the work project's scope counts it
        Assert.Equal("REFUSED", Code(await site.QueryAsync(SearchQuery, new { t = " " })));
    }

    /// <summary>A node asked at an instant inside a run is read at the run's end, and says the instant it read.</summary>
    [Fact]
    public async Task AtlasNode_AsOf_InsideARun_ReadAtItsEnd()
    {
        await using var g = await GraphHub.StartAsync();
        var started = g.Hub.Time.GetUtcNow();
        await TablesAsync(g, g.Personal, "Hub.cs", [("hub", "far")]);
        var inside = g.Tick();
        g.Tick();
        await g.NodesAsync(g.Personal, ("table:far", "Far renamed in the run"));
        g.Tick();
        var run = await Generations(g).RecordAsync(new AtlasGenerationDraft(AtlasGeneration.ByPush, started,
                new Dictionary<long, AtlasOrgCounts> { [g.Personal] = AtlasOrgCounts.Zero }, 0, 0), ChangeContext.Owner,
            Ct);
        using var site = await SiteSession.SignInAsync(g.Hub);
        const string Q =
            "query($r: String!, $at: DateTime, $first: Int) { atlasNode(view: DATA_MODEL, ref: $r, asOf: $at) { asOf node { ref } "
            + "edges(first: $first) { edges { node { other { ref label } } } } } }";

        foreach (var first in new int?[] { null, 1 }) // the first page read with the node, and a page read again
        {
            var detail = Data(await site.QueryAsync(Q, new { r = "table:hub", at = inside, first }), "atlasNode");
            Assert.Equal(run.At, Instant(detail["asOf"]));
            Assert.Equal("Far renamed in the run",
                detail["edges"]!["edges"]![0]!["node"]!["other"]!["label"]!.GetValue<string>());
        }

        Assert.Null(
            Data(await site.QueryAsync(Q, new { r = "table:hub", at = (DateTimeOffset?)null, first = (int?)null }),
                "atlasNode")["asOf"]);
    }
}
