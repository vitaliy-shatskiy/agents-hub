using System.Text;
using AgentsHub.Core;
using AgentsHub.Core.Graphql;
using AgentsHub.Core.Queue;
using AgentsHub.Graph;
using AgentsHub.Memory.Domain;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlGraphKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     Graph reads see only their scope's organisations and facts, before any limit or page is cut. One hub for the class:
///     each test reads only what it seeded.
/// </summary>
public sealed class GraphqlGraphTests(SharedGraphHub shared) : IClassFixture<SharedGraphHub>
{
    [Fact]
    public async Task GraphWalk_Neighbourhood_Depth1_EqualsGraphShow()
    {
        await using var g = await shared.WorldAsync();
        var (hub, other) = (g.Doc("hub"), g.Doc("other"));
        var feedback = await g.FactAsync(g.Personal, null, FactType.Feedback, "Builds run with nice.");
        var mine = await g.FactAsync(g.Personal, g.Cs.Id, FactType.Project, "The hub listens on a pipe.");
        var work = await g.FactAsync(g.Work, g.Wk.Id, FactType.Project, "The rollout goes region by region.");
        await g.EdgesAsync(g.Personal, (feedback, "cites", hub), (mine, "cites", hub), (hub, "names", other));
        await g.EdgesAsync(g.Work, (work, "cites", hub));
        using var site = await SiteSession.SignInAsync(g.Hub);

        var walked = Refs(Data(await WalkAsync(site, hub), "graphWalk")["nodes"]).Skip(1).Order(StringComparer.Ordinal)
            .ToList();
        var shown = (await g.Hub.App.Services.GetRequiredService<MemoryGrpcService>().GraphShow(new GraphShowRequest
        {
            Envelope = new Envelope { Agent = "owner", Cwd = Path.GetTempPath() }, Node = hub, Hops = 1, Limit = 200
        }, new ReplayCallContext("test", Ct))).Neighbors.Select(n => n.Node).Order(StringComparer.Ordinal).ToList();

        Assert.Equal(shown, walked);
        // fact ids come from the class's shared hub, so their ordinal order follows how many facts earlier tests made
        Assert.Equal([.. new[] { other, feedback, mine }.Order(StringComparer.Ordinal)], walked);
    }

    [Fact]
    public async Task GraphSearch_TextOver256_Refused()
    {
        await using var g = await shared.WorldAsync();
        using var site = await SiteSession.SignInAsync(g.Hub);

        Assert.Equal("REFUSED", Code(await site.QueryAsync(SearchQuery, new { t = new string('x', 257) })));
        Assert.Null(
            (await site.QueryAsync(SearchQuery, new { t = new string('x', 256) }))?["errors"]); // the cap itself passes
    }

    [Fact]
    public async Task GraphWalk_Impact_RulesReturned()
    {
        await using var g = await shared.WorldAsync();
        var (x, y, z, w) = (g.Doc("x"), g.Doc("y"), g.Doc("z"), g.Doc("w"));
        var fact = await g.FactAsync(g.Personal, null, FactType.Feedback, "x matters.");
        await g.EdgesAsync(g.Personal, (fact, "cites", x), (x, "blocks", y), (x, "cites", z), (w, "blocks", x));
        using var site = await SiteSession.SignInAsync(g.Hub);

        var walk = Data(await WalkAsync(site, x, 2, mode: "IMPACT"), "graphWalk");

        var rules = walk["rules"]!.AsArray()
            .ToDictionary(r => r!["kind"]!.GetValue<string>(), r => r!["direction"]!.GetValue<string>(), StringComparer.Ordinal);
        Assert.Equal("OUT", rules["blocks"]);
        Assert.Equal("IN", rules["cites"]);
        Assert.Equal(GraphQueries.Kinds.Count, rules.Count);
        // what depends on x: the fact citing it (against the arrow) and what it blocks (along); not what x cites, not its blocker
        Assert.Equal(new[] { x, y, fact }.Order(StringComparer.Ordinal),
            Refs(walk["nodes"]).Order(StringComparer.Ordinal));
        Assert.Equal("BOTH",
            Data(await WalkAsync(site, x), "graphWalk")["rules"]![0]!["direction"]!.GetValue<string>());
        Assert.Equal("REFUSED", Code(await WalkAsync(site, x, 4)));
        Assert.Null((await WalkAsync(site, x, 4, mode: "IMPACT"))?["errors"]);
    }

    [Fact]
    public async Task GraphWalk_InvisibleFact_NotReturned()
    {
        await using var g = await shared.WorldAsync();
        var (hidden, seen) = await g.CitingWk1Async();
        using var site = await SiteSession.SignInAsync(g.Hub);

        var nodes = Refs(Data(await WalkAsync(site, g.WkTask(1), 1, g.WkScope), "graphWalk")["nodes"]);

        Assert.Contains(seen, nodes, StringComparer.Ordinal);
        Assert.DoesNotContain(hidden, nodes, StringComparer.Ordinal);
    }

    [Fact]
    public async Task GraphActivity_HandEdges_NoneAtAnInvisibleFact()
    {
        await using var g = await shared.WorldAsync();
        var (hidden, seen) = await g.CitingWk1Async();
        var graph = g.Hub.App.Services.GetRequiredService<IGraphService>();
        await graph.LinkAsync(GraphQueries.ParseRef(seen), "relates", GraphQueries.ParseRef(g.WkTask(1)),
            ChangeContext.Owner, Ct);
        await graph.LinkAsync(GraphQueries.ParseRef(hidden), "relates", GraphQueries.ParseRef(g.WkTask(1)),
            ChangeContext.Owner, Ct);
        using var site = await SiteSession.SignInAsync(g.Hub);

        var rows = Data(await site.QueryAsync(
                "query($s: GraphScopeInput) { graphActivity(scope: $s, first: 50) { edges { node { id what from kind to by at } } } }",
                new { s = g.WkScope }), "graphActivity")["edges"]!.AsArray()
            .Select(e => $"{e!["node"]!["what"]}: {e["node"]!["from"]} -{e["node"]!["kind"]}-> {e["node"]!["to"]}").ToList();

        Assert.Contains($"edge added by hand: {seen} -relates-> {g.WkTask(1)}", rows, StringComparer.Ordinal);
        Assert.DoesNotContain(rows, r => r.Contains(hidden + " ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GraphActivity_ScanWithNoAdmittedRow_EmptyPageStillCarriesTheCursorOn()
    {
        await using var g = await shared.WorldAsync();
        var (a, b) = (g.Doc("scan-a"), g.Doc("scan-b"));
        await g.EdgesAsync(g.Personal, (a, "names", b));
        await g.Hub.App.Services.GetRequiredService<IGraphService>()
            .LinkAsync(GraphQueries.ParseRef(a), "relates", GraphQueries.ParseRef(b), ChangeContext.Owner, Ct);
        // more hand-edge rows than one page scans, of the scope's organisation, at nodes that do not exist: never a row
        await using (var c = HubDb.Open(new HubDbOptions { Path = g.Hub.DataPath }, false))
        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                              WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 4001)
                              INSERT INTO log_Change (At, Entity, EntityId, Op, After)
                              SELECT 0, 'graph-edge', 999999999, 'create',
                                     json_object('origin', 'agent', 'orgId', $org, 'fromId', -1, 'toId', -2, 'kind', 'relates')
                              FROM n
                              """;
            cmd.Parameters.AddWithValue("$org", g.Personal);
            Assert.Equal(4001, await cmd.ExecuteNonQueryAsync(Ct));
        }

        using var site = await SiteSession.SignInAsync(g.Hub);
        const string Query = "query($s: GraphScopeInput, $a: String) { graphActivity(scope: $s, first: 50, after: $a) "
                             + "{ edges { node { what from kind to } } pageInfo { hasNextPage endCursor } } }";
        var first = Data(await site.QueryAsync(Query, new { s = new { project = g.Cs.Key }, a = (string?)null }),
            "graphActivity");
        Assert.Empty(first["edges"]!.AsArray());
        Assert.True(first["pageInfo"]!["hasNextPage"]!.GetValue<bool>());
        var cursor = first["pageInfo"]!["endCursor"]?.GetValue<string>();
        Assert.NotNull(cursor);

        var next = Data(await site.QueryAsync(Query, new { s = new { project = g.Cs.Key }, a = cursor }),
                "graphActivity")["edges"]!.AsArray()
            .Select(e => $"{e!["node"]!["what"]}: {e["node"]!["from"]} -{e["node"]!["kind"]}-> {e["node"]!["to"]}");
        Assert.Contains($"edge added by hand: {a} -relates-> {b}", next, StringComparer.Ordinal);
    }

    // the schema's Node id guard exempts GraphEdge only because its id carries the type
    [Fact]
    public async Task GraphWalk_EdgeIds_CarryTheirType()
    {
        await using var g = await shared.WorldAsync();
        await g.CitingWk1Async();
        using var site = await SiteSession.SignInAsync(g.Hub);

        var edges = Data(await WalkAsync(site, g.WkTask(1), 2, g.WkScope), "graphWalk")["edges"]!.AsArray();

        Assert.NotEmpty(edges);
        Assert.All(edges, e => Assert.StartsWith("GraphEdge:",
            Encoding.UTF8.GetString(Convert.FromBase64String(e!["id"]!.GetValue<string>())),
            StringComparison.Ordinal));
    }

    [Fact]
    public async Task GraphWalk_NodeBehindInvisibleFact_NotReturned()
    {
        await using var g = await shared.WorldAsync();
        var behind = g.Doc("behind");
        var (hidden, _) = await g.CitingWk1Async();
        await g.EdgesAsync(g.Personal, (hidden, "cites", behind));
        using var site = await SiteSession.SignInAsync(g.Hub);

        var walk = Data(await WalkAsync(site, g.WkTask(1), 2, g.WkScope), "graphWalk");

        Assert.DoesNotContain(behind, Refs(walk["nodes"]), StringComparer.Ordinal);
        Assert.Equal(walk["edges"]!.AsArray().Count, walk["edgesTotal"]!.GetValue<int>());
        Assert.DoesNotContain(walk["edges"]!.AsArray(),
            e => string.Equals(e!["from"]!.GetValue<string>(), hidden, StringComparison.Ordinal) || string.Equals(e["to"]!.GetValue<string>(), behind, StringComparison.Ordinal));
        // positive control: in the personal scope the fact and the node behind it are walked
        Assert.Contains(behind, Refs(Data(await WalkAsync(site, hidden), "graphWalk")["nodes"]), StringComparer.Ordinal);
    }

    [Fact]
    public async Task GraphWalk_InvisibleFocus_NotFound()
    {
        await using var g = await shared.WorldAsync();
        var (hidden, _) = await g.CitingWk1Async();
        using var site = await SiteSession.SignInAsync(g.Hub);

        var body = await WalkAsync(site, hidden, 1, g.WkScope);

        Assert.Equal("NOT_FOUND", Code(body));
        Assert.Null(body?["data"]);
        Assert.DoesNotContain("pipe", body!.ToJsonString(), StringComparison.Ordinal); // the fact's text
    }

    [Fact]
    public async Task GraphPaths_InvisibleEnd_NotFound()
    {
        await using var g = await shared.WorldAsync();
        var (hidden, seen) = await g.CitingWk1Async();
        using var site = await SiteSession.SignInAsync(g.Hub);

        Assert.Equal("NOT_FOUND",
            Code(await site.QueryAsync(PathsQuery, new { a = g.WkTask(1), b = hidden, s = g.WkScope })));
        Assert.Equal("NOT_FOUND",
            Code(await site.QueryAsync(PathsQuery, new { a = hidden, b = g.WkTask(1), s = g.WkScope })));
        // positive control: a visible end
        Assert.Single(Data(await site.QueryAsync(PathsQuery, new { a = g.WkTask(1), b = seen, s = g.WkScope }),
            "graphPaths")["paths"]!.AsArray());
    }

    [Fact]
    public async Task GraphNode_InvisibleFact_Null()
    {
        await using var g = await shared.WorldAsync();
        var (hidden, _) = await g.CitingWk1Async();
        using var site = await SiteSession.SignInAsync(g.Hub);

        var body = await site.QueryAsync(NodeQuery, new { r = hidden, s = g.WkScope });

        Assert.Null(body?["errors"]);
        Assert.Null(body!["data"]!["graphNode"]);
        Assert.Equal(hidden,
            Data(await site.QueryAsync(NodeQuery, new { r = hidden }), "graphNode")["ref"]!.GetValue<string>());
    }

    [Fact]
    public async Task GraphNode_WorkNode_NullInPersonalScope()
    {
        await using var g = await shared.WorldAsync();
        await g.CitingWk1Async();
        using var site = await SiteSession.SignInAsync(g.Hub);

        var personal = await site.QueryAsync(NodeQuery, new { r = g.WkTask(1) });
        Assert.Null(personal?["errors"]);
        Assert.Null(personal!["data"]!["graphNode"]);
        var node = Data(await site.QueryAsync(NodeQuery, new { r = g.WkTask(1), s = g.WkScope }), "graphNode");
        Assert.Equal((g.WkTask(1), true), (node["ref"]!.GetValue<string>(), node["work"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task GraphNode_Edges_InvisibleFact_NotListedNorCounted()
    {
        await using var g = await shared.WorldAsync();
        var shared1 = g.Doc("shared");
        var visible = new List<string>();
        for (var i = 0; i < 3; i++)
            visible.Add(await g.FactAsync(g.Work, g.Wk.Id, FactType.Project, $"Work fact {i}."));
        var hidden = new List<string>();
        for (var i = 0; i < 2; i++)
            hidden.Add(await g.FactAsync(g.Personal, g.Cs.Id, FactType.Project, $"Personal fact {i}."));
        await g.EdgesAsync(g.Personal, [.. visible.Concat(hidden).Select(f => (f, "cites", shared1))]);
        using var site = await SiteSession.SignInAsync(g.Hub);

        var first =
            Data(await site.QueryAsync(NodeQuery, new { r = shared1, s = g.WkScope, first = 2 }),
                "graphNode")["edges"]!;
        var second = Data(
            await site.QueryAsync(NodeQuery,
                new
                {
                    r = shared1, s = g.WkScope, first = 2, after = first["pageInfo"]!["endCursor"]!.GetValue<string>()
                }),
            "graphNode")["edges"]!;

        Assert.Equal((3, 3), (first["total"]!.GetValue<int>(), second["total"]!.GetValue<int>()));
        Assert.Equal("cites=3", string.Join(',', first["byKind"]!.AsArray().Select(k => $"{k!["kind"]}={k["count"]}")));
        Assert.Equal((2, true), (first["edges"]!.AsArray().Count, first["pageInfo"]!["hasNextPage"]!.GetValue<bool>()));
        Assert.Equal((1, false),
            (second["edges"]!.AsArray().Count, second["pageInfo"]!["hasNextPage"]!.GetValue<bool>()));
        var others = first["edges"]!.AsArray().Concat(second["edges"]!.AsArray())
            .Select(e => e!["node"]!["other"]!["ref"]!.GetValue<string>()).ToList();
        Assert.Equal(visible.Order(StringComparer.Ordinal), others.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task GraphWalk_EdgesTotal_AfterVisibility()
    {
        await using var g = await shared.WorldAsync();
        var x = g.Doc("x");
        var hidden = await g.FactAsync(g.Personal, g.Cs.Id, FactType.Project, "Personal fact.");
        var seen = await g.FactAsync(g.Work, g.Wk.Id, FactType.Project, "Work fact.");
        await g.EdgesAsync(g.Personal, (hidden, "cites", x), (hidden, "names", x), (hidden, "references", x),
            (seen, "cites", x));
        using var site = await SiteSession.SignInAsync(g.Hub);

        var walk = Data(await WalkAsync(site, x, 1, g.WkScope), "graphWalk");
        var all = Data(await WalkAsync(site, x), "graphWalk");

        Assert.Equal((1, 1, false),
            (walk["edgesTotal"]!.GetValue<int>(), walk["edges"]!.AsArray().Count,
                walk["edgesCapped"]!.GetValue<bool>()));
        Assert.Equal(3,
            all["edgesTotal"]!
                .GetValue<int>()); // positive control: the personal scope sees the personal fact's 3, not the work one
    }

    [Fact]
    public async Task GraphWalk_WorkNode_NotInPersonalScope()
    {
        await using var g = await shared.WorldAsync();
        var (mine, also, task) = (g.Doc("mine"), g.Doc("also"), g.WkTask(1));
        await g.NodesAsync(g.Work, task);
        await g.EdgesAsync(g.Personal, (mine, "names", task), (mine, "names", also));
        using var site = await SiteSession.SignInAsync(g.Hub);

        var walk = Data(await WalkAsync(site, mine), "graphWalk");

        Assert.Equal([mine, also], Refs(walk["nodes"]));
        Assert.Equal(1, walk["edgesTotal"]!.GetValue<int>());
        Assert.False(walk["nodes"]![0]!["work"]!.GetValue<bool>());
        Assert.Equal("NOT_FOUND", Code(await WalkAsync(site, task)));
        var scoped = Data(await WalkAsync(site, mine, 1, g.WkScope), "graphWalk");
        Assert.Contains(task, Refs(scoped["nodes"]), StringComparer.Ordinal);
        Assert.True(scoped["edges"]!.AsArray().Single(e => string.Equals(e!["to"]!.GetValue<string>(), task, StringComparison.Ordinal))!["work"]!
            .GetValue<bool>());
    }

    [Fact]
    public async Task GraphWalk_TaskOfAnotherOrg_NoTaskState()
    {
        await using var g = await shared.WorldAsync();
        var (note, task) = (g.Doc("note"), g.WkTask(5));
        var ubt = TaskHub.Ubt(g.Hub);
        for (var i = 0; i < 5; i++)
            await ubt.CreateTaskAsync(new NewTask(g.Wk.Key, $"Secret work {i}"), ChangeContext.Owner, Ct);
        // a personal note cites W-5: the citation creates the task node in the note's organisation
        await g.EdgesAsync(g.Personal, (note, "cites", task));
        using var site = await SiteSession.SignInAsync(g.Hub);

        var personal = Data(await WalkAsync(site, note), "graphWalk")["nodes"]!.AsArray()
            .Single(n => string.Equals(n!["ref"]!.GetValue<string>(), task, StringComparison.Ordinal))!;
        var scoped = Data(await WalkAsync(site, note, 1, g.WkScope), "graphWalk")["nodes"]!.AsArray()
            .Single(n => string.Equals(n!["ref"]!.GetValue<string>(), task, StringComparison.Ordinal))!;

        Assert.Null(personal["task"]);
        Assert.Equal($"{g.Wk.Key}-5", personal["label"]!.GetValue<string>());
        Assert.Equal(("Secret work 4", g.Wk.Key),
            (scoped["task"]!["title"]!.GetValue<string>(), scoped["task"]!["project"]!.GetValue<string>()));
    }

    [Fact]
    public async Task GraphWalk_1000Nodes_Answers()
    {
        await using var g = await shared.WorldAsync();
        var hub = g.Doc("hub");
        var facts = new List<string>();
        for (var i = 0; i < 250; i++)
            facts.Add(await g.FactAsync(g.Personal, null, FactType.Feedback, $"Visible fact {i}."));
        var docs = Enumerable.Range(0, 950).Select(i => g.Doc($"n{i:D4}")).ToList();
        await g.EdgesAsync(g.Personal, [.. docs.Concat(facts).Select(n => (hub, "names", n))]);
        using var site = await SiteSession.SignInAsync(g.Hub);

        var body = await WalkAsync(site, hub);

        var walk = Data(body, "graphWalk");
        Assert.Equal(1001, walk["nodes"]!.AsArray().Count);
        Assert.True(walk["nodesCapped"]!.GetValue<bool>());
        Assert.Equal(1000, walk["edgesTotal"]!.GetValue<int>());
        Assert.Equal(1000, walk["edges"]!.AsArray().Count);
    }

    [Fact]
    public async Task GraphWalk_UnknownFocus_NotFound()
    {
        await using var g = await shared.WorldAsync();
        using var site = await SiteSession.SignInAsync(g.Hub);
        Assert.Equal("NOT_FOUND", Code(await WalkAsync(site, g.Doc("nowhere"))));
        Assert.Equal("REFUSED", Code(await WalkAsync(site, "no-colon")));
    }

    [Fact]
    public async Task GraphPaths_ThreeIndependent_OthersListed()
    {
        await using var g = await shared.WorldAsync();
        var (a, b, m1, m2, m3, x, y) = (g.Doc("a"), g.Doc("b"), g.Doc("m1"), g.Doc("m2"), g.Doc("m3"), g.Doc("x"),
            g.Doc("y"));
        await g.EdgesAsync(g.Personal, (a, "names", m1), (m1, "names", b),
            (a, "names", m2), (m2, "names", x), (x, "names", b),
            (a, "names", m3), (m3, "names", y), (y, "names", b),
            (m1, "relates", m2));
        using var site = await SiteSession.SignInAsync(g.Hub);

        var paths = Data(await site.QueryAsync(PathsQuery, new { a, b }), "graphPaths");

        Assert.Equal((a, b, 6),
            (paths["from"]!["ref"]!.GetValue<string>(), paths["to"]!["ref"]!.GetValue<string>(),
                paths["maxSteps"]!.GetValue<int>()));
        Assert.Equal([2, 3, 3], paths["paths"]!.AsArray().Select(p => p!["edges"]!.AsArray().Count));
        Assert.Equal([a, m1, b], Refs(paths["paths"]![0]!["nodes"]));
        var other = Assert.Single(paths["others"]!.AsArray());
        Assert.Equal((m1, m2), (other!["from"]!.GetValue<string>(), other["to"]!.GetValue<string>()));
    }

    [Fact]
    public async Task GraphNode_EdgesKeysetPages_NoDuplicates()
    {
        await using var g = await shared.WorldAsync();
        var center = g.Doc("center");
        await g.EdgesAsync(g.Personal, [.. Enumerable.Range(0, 250).Select(i => (center, "names", g.Doc($"e{i:D3}")))]);
        using var site = await SiteSession.SignInAsync(g.Hub);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? after = null;
        foreach (var (count, more) in new[] { (100, true), (100, true), (50, false) })
        {
            var edges =
                Data(await site.QueryAsync(NodeQuery, new { r = center, first = 500, after }), "graphNode")["edges"]!;
            Assert.Equal(250, edges["total"]!.GetValue<int>());
            Assert.Equal((count, more),
                (edges["edges"]!.AsArray().Count, edges["pageInfo"]!["hasNextPage"]!.GetValue<bool>()));
            foreach (var e in edges["edges"]!.AsArray())
                Assert.True(seen.Add(e!["node"]!["edge"]!["id"]!.GetValue<string>()));
            after = edges["pageInfo"]!["endCursor"]!.GetValue<string>();
        }

        Assert.Equal(250, seen.Count);
    }

    [Fact]
    public async Task GraphNode_RelayRefetchById_KeepsTheScope()
    {
        await using var g = await shared.WorldAsync();
        var (task, mine) = (g.WkTask(1), g.Doc("mine"));
        await g.NodesAsync(g.Work, task);
        await g.NodesAsync(g.Personal, mine);
        using var site = await SiteSession.SignInAsync(g.Hub);
        const string Refetch = "query($id: ID!) { node(id: $id) { ... on GraphNode { ref work } } }";
        var workId = Data(await site.QueryAsync(NodeQuery, new { r = task, s = g.WkScope }), "graphNode")["id"]!
            .GetValue<string>();
        var mineId = Data(await site.QueryAsync(NodeQuery, new { r = mine }), "graphNode")["id"]!.GetValue<string>();

        Assert.Equal(task,
            Data(await site.QueryAsync(Refetch, new { id = workId }), "node")["ref"]!.GetValue<string>());
        Assert.Equal(mine,
            Data(await site.QueryAsync(Refetch, new { id = mineId }), "node")["ref"]!.GetValue<string>());
        // the personal-scope id never reads the work node, and a node raised to work-class since refetches as null there
        await g.NodesAsync(g.Work, mine);
        var raised = await site.QueryAsync(Refetch, new { id = mineId });
        Assert.Null(raised?["errors"]);
        Assert.Null(raised!["data"]!["node"]);
    }

    [Fact]
    public async Task TaskNeighbours_InvisibleFact_NotListed()
    {
        await using var g = await shared.WorldAsync();
        await TaskHub.Ubt(g.Hub).CreateTaskAsync(new NewTask(g.Wk.Key, "Client rollout"), ChangeContext.Owner, Ct);
        var (hidden, seen) = await g.CitingWk1Async();
        using var site = await SiteSession.SignInAsync(g.Hub);

        var neighbours =
            Data(
                    await site.QueryAsync(
                        $"{{ task(displayId: \"{g.Wk.Key}-1\") {{ neighbours {{ kind key edge outgoing }} }} }}"),
                    "task")["neighbours"]!
                .AsArray();

        var keys = neighbours.Select(n => n!["kind"]!.GetValue<string>() + ":" + n["key"]!.GetValue<string>()).ToList();
        Assert.Contains(seen, keys, StringComparer.Ordinal);
        Assert.DoesNotContain(hidden, keys, StringComparer.Ordinal);
        Assert.All(neighbours,
            n => Assert.Equal(("cites", false), (n!["edge"]!.GetValue<string>(), n["outgoing"]!.GetValue<bool>())));
    }

    [Fact]
    public async Task GraphWalk_D108_CardlessPersonalFeedbackFact_NotInAWorkProject()
    {
        await using var g = await shared.WorldAsync();
        var task = g.WkTask(1);
        await TaskHub.Ubt(g.Hub).CreateTaskAsync(new NewTask(g.Wk.Key, "Client rollout"), ChangeContext.Owner, Ct);
        await g.NodesAsync(g.Work, task);
        // the personal feedback fact in no card: the work project's scope does not see it
        var feedback = await g.FactAsync(g.Personal, null, FactType.Feedback, "Builds run with nice.");
        var seen = await g.FactAsync(g.Work, g.Wk.Id, FactType.Project, "The rollout goes region by region.");
        await g.EdgesAsync(g.Personal, (feedback, "cites", task), (seen, "cites", task));
        using var site = await SiteSession.SignInAsync(g.Hub);

        var walked = Refs(Data(await WalkAsync(site, task, 1, g.WkScope), "graphWalk")["nodes"]);
        var neighbours =
            Data(await site.QueryAsync($"{{ task(displayId: \"{g.Wk.Key}-1\") {{ neighbours {{ kind key }} }} }}"),
                    "task")["neighbours"]!.AsArray()
                .Select(n => n!["kind"]!.GetValue<string>() + ":" + n["key"]!.GetValue<string>()).ToList();

        Assert.Contains(seen, walked, StringComparer.Ordinal);
        Assert.DoesNotContain(feedback, walked, StringComparer.Ordinal);
        Assert.Contains(seen, neighbours, StringComparer.Ordinal);
        Assert.DoesNotContain(feedback, neighbours, StringComparer.Ordinal);
        Assert.Equal("NOT_FOUND", Code(await WalkAsync(site, feedback, 1, g.WkScope)));
        // positive control: the personal scope (All projects) sees it
        Assert.Equal(feedback,
            Data(await site.QueryAsync(NodeQuery, new { r = feedback }), "graphNode")["ref"]!.GetValue<string>());
    }
}
