using System.Text.Json.Nodes;
using AgentsHub.Atlas;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Storage;
using static AgentsHub.EndToEnd.Tests.GraphqlAtlasKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Each test runs a hub of its own: they count over every personal organisation.</summary>
public sealed class GraphqlAtlasHomeTests
{
    private const string ScenariosQuery = "query($first: Int) { atlasHome { scenarios(first: $first) { key } } }";

    [Fact]
    public async Task AtlasHome_EightCards()
    {
        await using var g = await GraphHub.StartAsync();
        await TablesAsync(g, g.Personal, "Model.cs", [("ord_Order", "ord_Customer")],
            [new NodeAttrDraft(T("ord_Order"), """{"module":"Core"}""")]);
        var generation = await RecordAsync(g, g.Personal);
        using var site = await SiteSession.SignInAsync(g.Hub);

        var home = Data(await site.QueryAsync(HomeQuery, new { }), "atlasHome");
        var cards = await AtlasOf(g).HomeAsync(await ScopeAsync(g), Ct);

        Assert.Equal(["LANDSCAPE", "PROJECT", "DYNAMIC", "DEPLOYMENT", "DATA_MODEL", "MATRIX", "DECISIONS", "HOOKS"],
            home["views"]!.AsArray().Select(v => v!["view"]!.GetValue<string>()));
        var dataModel = home["views"]![4]!;
        Assert.Equal(cards[4].Units.Select(u => (u.Unit, u.Count)),
            dataModel["units"]!.AsArray().Select(u => (u!["unit"]!.GetValue<string>(), u["count"]!.GetValue<int>())));
        Assert.Equal([("tables", 2), ("modules", 1), ("references", 1)],
            dataModel["units"]!.AsArray().Select(u => (u!["unit"]!.GetValue<string>(), u["count"]!.GetValue<int>())));
        Assert.Equal((generation.Id, 1),
            (Decoded(home["generation"]!["id"]!.GetValue<string>()), home["generation"]!["slots"]!.GetValue<int>()));
        Assert.Equal(g.Hub.Time.GetUtcNow(), Instant(home["readAt"]));
    }

    /// <summary>The Dynamic row's scenarios by key, <c>first</c> clamped to 1..200.</summary>
    [Fact]
    public async Task AtlasHome_Scenarios_DynamicViewsByKey()
    {
        await using var g = await GraphHub.StartAsync();

        static NodeRef S(string key)
        {
            return new NodeRef(NodeKinds.Scenario, key);
        }

        const string steps = """{"name":"S","actors":[],"steps":[{"n":1}]}""";
        await g.Graph.ReplaceEdgesAsync(g.Personal, "parser:scenarios", "C:/r/planned/scenarios.json",
            [new EdgeDraft(S("r@scenario:write"), EdgeKinds.Names, T("ord_Order"))], null,
            [new NodeAttrDraft(S("r@scenario:write"), steps), new NodeAttrDraft(S("r@scenario:read"), steps)],
            ChangeContext.Owner, Ct);
        await g.Graph.ReplaceEdgesAsync(g.Work, "parser:scenarios", "C:/w/planned/scenarios.json", [], null,
            [new NodeAttrDraft(S("w@scenario:deploy"), steps)], ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(g.Hub);
        const string query =
            "query($s: GraphScopeInput, $first: Int) { atlasHome(scope: $s) { scenarios(first: $first) { ref key label } } }";

        var all = Data(await site.QueryAsync(query, new { }), "atlasHome")["scenarios"]!.AsArray();
        var service = await AtlasOf(g).ViewAsync(AtlasView.Dynamic, await ScopeAsync(g), null, Ct);

        Assert.Equal(["r@scenario:read", "r@scenario:write"], all.Select(s => s!["key"]!.GetValue<string>()));
        Assert.Equal(
            service.Nodes.Where(n => n.Node.Ref.Kind == NodeKinds.Scenario).Select(n => n.Node.Ref.ToString())
                .Order(StringComparer.Ordinal), Refs(all));
        Assert.Equal(
            service.Nodes.Select(n => n.Node).Where(n => n.Ref.Kind == NodeKinds.Scenario)
                .OrderBy(n => n.Ref.Key, StringComparer.Ordinal).Select(n => n.Label),
            all.Select(s => s!["label"]!.GetValue<string>()));
        var first = Data(await site.QueryAsync(query, new { first = 1 }), "atlasHome")["scenarios"]!.AsArray();
        Assert.Equal(["scenario:r@scenario:read"], Refs(first));
        // the work filter's scope sees the work organisation's scenario alone
        var work = Data(await site.QueryAsync(query, new { s = new { org = "WORK" } }), "atlasHome")["scenarios"]!
            .AsArray();
        Assert.Equal(["scenario:w@scenario:deploy"], Refs(work));
    }

    private static List<string> ScenarioKeys(JsonNode? body)
    {
        return [.. Data(body, "atlasHome")["scenarios"]!.AsArray().Select(s => s!["key"]!.GetValue<string>())];
    }

    /// <summary>The 2,000-node cap counts scenarios only, not other nodes of the same origin.</summary>
    [Fact]
    public async Task AtlasHome_Scenarios_2001OtherNodesOfTheOrigin_EveryScenario()
    {
        await using var g = await GraphHub.StartAsync();
        const string steps = """{"name":"S","actors":[],"steps":[{"n":1}]}""";
        await g.Graph.ReplaceEdgesAsync(g.Personal, "parser:scenarios", "C:/r/planned/tables.json",
            [
                .. Enumerable.Range(0, 2001)
                    .Select(i => new EdgeDraft(T($"a{i:0000}"), EdgeKinds.References, T($"b{i:0000}")))
            ], null,
            [.. Enumerable.Range(0, 2001).Select(i => new NodeAttrDraft(T($"a{i:0000}"), steps))], ChangeContext.Owner,
            Ct);
        await g.Graph.ReplaceEdgesAsync(g.Personal, "parser:scenarios", "C:/r/planned/scenarios.json", [], null,
        [
            .. new[] { "r@scenario:c", "r@scenario:a", "r@scenario:b" }.Select(k =>
                new NodeAttrDraft(new NodeRef(NodeKinds.Scenario, k), steps))
        ], ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(g.Hub);

        Assert.Equal(["r@scenario:a", "r@scenario:b", "r@scenario:c"],
            ScenarioKeys(await site.QueryAsync(ScenariosQuery, new { })));
    }

    /// <summary><c>first</c> is clamped to 1..200.</summary>
    [Fact]
    public async Task AtlasHome_Scenarios_FirstClampedTo1Through200()
    {
        await using var g = await GraphHub.StartAsync();
        const string steps = """{"name":"S","actors":[],"steps":[{"n":1}]}""";
        await g.Graph.ReplaceEdgesAsync(g.Personal, "parser:scenarios", "C:/r/planned/scenarios.json", [], null,
        [
            .. Enumerable.Range(0, 201).Select(i =>
                new NodeAttrDraft(new NodeRef(NodeKinds.Scenario, $"r@scenario:{i:000}"), steps))
        ], ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(g.Hub);

        Assert.Equal(["r@scenario:000"], ScenarioKeys(await site.QueryAsync(ScenariosQuery, new { first = 0 })));
        Assert.Equal(["r@scenario:000"], ScenarioKeys(await site.QueryAsync(ScenariosQuery, new { first = -5 })));
        var most = ScenarioKeys(await site.QueryAsync(ScenariosQuery, new { first = 500 }));
        Assert.Equal((200, "r@scenario:000", "r@scenario:199"), (most.Count, most[0], most[^1]));
        Assert.Equal(200, ScenarioKeys(await site.QueryAsync(ScenariosQuery, new { })).Count);
    }

    [Fact]
    public async Task AtlasGenerations_KeysetPages_NewestFirst()
    {
        await using var g = await GraphHub.StartAsync();
        var first = await RecordAsync(g, g.Personal);
        g.Tick();
        var second = await RecordAsync(g, g.Personal);
        g.Tick();
        var workOnly = await RecordAsync(g, g.Work);
        g.Tick();
        var third = await RecordAsync(g, g.Personal, g.Work);
        using var site = await SiteSession.SignInAsync(g.Hub);

        var page1 = Data(await site.QueryAsync(GenerationsQuery, new { first = 2 }), "atlasGenerations");
        var page2 = Data(
            await site.QueryAsync(GenerationsQuery,
                new { first = 2, after = page1["pageInfo"]!["endCursor"]!.GetValue<string>() }), "atlasGenerations");
        var work = Data(await site.QueryAsync(GenerationsQuery, new { s = new { project = "WK" } }),
            "atlasGenerations");

        List<long> Ids(JsonNode c)
        {
            return [.. c["edges"]!.AsArray().Select(e => Decoded(e!["node"]!["id"]!.GetValue<string>()))];
        }

        Assert.Equal([third.Id, second.Id], Ids(page1));
        Assert.True(page1["pageInfo"]!["hasNextPage"]!.GetValue<bool>());
        Assert.Equal([first.Id], Ids(page2));
        Assert.False(page2["pageInfo"]!["hasNextPage"]!.GetValue<bool>());
        // the third counted two organisations: a personal scope sees the personal one's counts only
        Assert.Equal(1, page1["edges"]![0]!["node"]!["slots"]!.GetValue<int>());
        Assert.Equal([third.Id, workOnly.Id, second.Id, first.Id], Ids(work));
        Assert.Equal(2, work["edges"]![0]!["node"]!["slots"]!.GetValue<int>());
        Assert.Equal("BAD_CURSOR", Code(await site.QueryAsync(GenerationsQuery, new { after = "nonsense" })));
    }
}
