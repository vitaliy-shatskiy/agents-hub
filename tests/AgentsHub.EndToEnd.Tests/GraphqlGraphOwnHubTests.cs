using System.Globalization;
using System.Text;
using AgentsHub.Graph;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.GraphqlGraphKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     Graph reads that need a hub of their own: the work organisation, colour slots, counts over every personal
///     organisation, graph off, a counting or racing service.
/// </summary>
public sealed class GraphqlGraphOwnHubTests
{
    [Fact]
    public async Task GraphScopes_WorkFilterNoProject_TheOneWorkOrgElseRefused()
    {
        await using var g = await GraphHub.StartAsync();
        await g.NodesAsync(g.Work, "task:WK-1", "doc:work");
        await g.NodesAsync(g.Personal, "doc:personal", "doc:personal2");
        await g.EdgesAsync(g.Work, ("task:WK-1", "names", "doc:work"), ("task:WK-1", "names", "doc:personal"));
        await g.EdgesAsync(g.Personal, ("doc:personal2", "names", "doc:personal"));
        using var site = await SiteSession.SignInAsync(g.Hub);

        var walk = Data(await WalkAsync(site, "task:WK-1", 1, new { org = "WORK" }), "graphWalk");
        Assert.Equal(["task:WK-1", "doc:work"], Refs(walk["nodes"]));
        Assert.Equal("NOT_FOUND", Code(await WalkAsync(site, "doc:personal2", 1, new { org = "WORK" })));

        await TaskHub.Ubt(g.Hub).CreateOrgAsync("Globex", DataClass.Work, ChangeContext.Owner, Ct);
        var refused = await WalkAsync(site, "task:WK-1", 1, new { org = "WORK" });
        Assert.Equal("REFUSED", Code(refused));
        Assert.Null(refused?["data"]);
        // a work project names the one
        Assert.Equal(["task:WK-1", "doc:work"],
            Refs(Data(await WalkAsync(site, "task:WK-1", 1, new { project = "WK", org = "WORK" }),
                "graphWalk")["nodes"]));
    }

    [Fact]
    public async Task GraphWalk_TaskTitlesSlotsAndFactStale()
    {
        await using var g = await GraphHub.StartAsync();
        var ubt = TaskHub.Ubt(g.Hub);
        await ubt.CreateTaskAsync(new NewTask("DM", "Confirmed task"), ChangeContext.Owner, Ct);
        var agent = new ChangeContext("s1", null, null, "codex", null);
        await ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, "AG", "By an agent"), agent, Ct);
        await ubt.CreateTaskAsync(new NewTask("AG", "Agent task"), agent, Ct);
        var stale = await g.FactAsync(g.Personal, null, FactType.Feedback, "Stale fact.");
        await g.Hub.App.Services.GetRequiredService<IMemoryService>().MarkStaleAsync(
            [long.Parse(stale[7..], CultureInfo.InvariantCulture)],
            "the file changed", ChangeContext.Owner, Ct);
        await g.EdgesAsync(g.Personal, (stale, "cites", "task:DM-1"), (stale, "cites", "task:AG-1"));
        using var site = await SiteSession.SignInAsync(g.Hub);

        var nodes = Data(await WalkAsync(site, stale), "graphWalk")["nodes"]!.AsArray()
            .ToDictionary(n => n!["ref"]!.GetValue<string>());

        Assert.Equal((true, false, "the file changed"), (nodes[stale]!["fact"]!["stale"]!.GetValue<bool>(),
            nodes[stale]!["fact"]!["retired"]!.GetValue<bool>(),
            nodes[stale]!["fact"]!["staleReason"]!.GetValue<string>()));
        var cs = nodes["task:DM-1"]!["task"]!;
        Assert.Equal(("DM-1", "Confirmed task", "open", "DM", 1), (cs["code"]!.GetValue<string>(),
            cs["title"]!.GetValue<string>(), cs["status"]!.GetValue<string>(),
            cs["project"]!.GetValue<string>(), cs["colourSlot"]!.GetValue<int>()));
        var ag = nodes["task:AG-1"]!["task"]!;
        Assert.Equal("Agent task", ag["title"]!.GetValue<string>());
        Assert.Null(ag["colourSlot"]);
        Assert.Null(nodes["task:DM-1"]!["fact"]);
    }

    [Fact]
    public async Task GraphSearch_KeySuffixMatch_ScopeOnly_CappedAt50()
    {
        await using var g = await GraphHub.StartAsync();
        await g.NodesAsync(g.Personal, [.. Enumerable.Range(0, 60).Select(i => $"doc:lib{i:D2}/README.md")]);
        await g.NodesAsync(g.Personal, "doc:lib/NOTREADME.md");
        await g.NodesAsync(g.Work, [.. Enumerable.Range(0, 5).Select(i => $"doc:work{i}/README.md")]);
        using var site = await SiteSession.SignInAsync(g.Hub);

        var search = Data(await site.QueryAsync(SearchQuery, new { t = "README.md" }), "graphSearch");

        Assert.True(search["capped"]!.GetValue<bool>());
        var refs = Refs(search["nodes"]);
        Assert.Equal(50, refs.Count);
        Assert.All(refs, r => Assert.StartsWith("doc:lib", r, StringComparison.Ordinal));
        Assert.DoesNotContain("doc:lib/NOTREADME.md", refs);
        var work = Data(await site.QueryAsync(SearchQuery, new { t = "README.md", s = new { org = "WORK" } }),
            "graphSearch");
        Assert.Equal((5, false), (work["nodes"]!.AsArray().Count, work["capped"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task GraphSearch_InvisibleFact_NotAHitNorCounted()
    {
        await using var g = await GraphHub.StartAsync();
        var hidden = new List<string>();
        for (var i = 0; i < 3; i++)
            hidden.Add(await g.FactAsync(g.Personal, g.Cs.Id, FactType.Project, $"Hidden fact {i}."));
        await g.NodesAsync(g.Personal, [.. hidden.Select(h => (h, "needle"))]);
        await g.NodesAsync(g.Personal, [.. Enumerable.Range(0, 50).Select(i => ($"doc:hay{i:D2}", "needle"))]);
        using var site = await SiteSession.SignInAsync(g.Hub);

        var exact = Data(await site.QueryAsync(SearchQuery, new { t = "needle", s = Wk }), "graphSearch");
        await g.NodesAsync(g.Work, [.. Enumerable.Range(0, 4).Select(i => ($"doc:straw{i}", "needle"))]);
        var over = Data(await site.QueryAsync(SearchQuery, new { t = "needle", s = Wk }), "graphSearch");

        Assert.Equal((50, false), (exact["nodes"]!.AsArray().Count, exact["capped"]!.GetValue<bool>()));
        Assert.DoesNotContain(Refs(exact["nodes"]), hidden.Contains);
        Assert.Equal((50, true), (over["nodes"]!.AsArray().Count, over["capped"]!.GetValue<bool>()));
        Assert.DoesNotContain(Refs(over["nodes"]), hidden.Contains);
        // positive control: the personal scope sees the facts
        Assert.Equal([hidden[0]],
            Refs(Data(await site.QueryAsync(SearchQuery, new { t = hidden[0][5..] }), "graphSearch")["nodes"]));
        Assert.Empty(Refs(
            Data(await site.QueryAsync(SearchQuery, new { t = hidden[0][5..], s = Wk }), "graphSearch")["nodes"]));
    }

    [Fact]
    public async Task GraphSearch_PageCapStopsTheRead_SaysCapped()
    {
        await using var g = await GraphHub.StartAsync();
        // by kind doc &lt; fact &lt; file: more refused facts than the ten-page read cap holds, then a hit the read never reaches
        await g.NodesAsync(g.Personal, ("doc:early0", "needle"), ("doc:early1", "needle"));
        await g.NodesAsync(g.Personal, [.. Enumerable.Range(0, 520).Select(i => ($"fact:F-{900000 + i}", "needle"))]);
        await g.NodesAsync(g.Personal, ("file:late", "needle"));
        using var site = await SiteSession.SignInAsync(g.Hub);

        var found = Data(await site.QueryAsync(SearchQuery, new { t = "needle" }), "graphSearch");

        Assert.Equal(["doc:early0", "doc:early1"], Refs(found["nodes"]));
        Assert.True(found["capped"]!.GetValue<bool>());
    }

    [Fact]
    public async Task GraphFields_GraphOff_RefusedBeforeAnyArgumentCheck()
    {
        await using var dev = await TaskHub.StartAsync();
        using var site = await SiteSession.SignInAsync(dev);
        var badNodeId = Convert.ToBase64String(Encoding.UTF8.GetBytes("GraphNode:!not-a-graph-node-id!"));
        (string Query, object? Vars)[] asks =
        [
            ("{ graphWalk(focus: \"task:DM-1\", mode: NEIGHBOURHOOD, depth: 9) { readAt } }", null),
            ("{ graphSearch(text: \" \") { capped } }", null),
            ("{ graphPaths(from: \"bad\", to: \"bad\") { maxSteps } }", null),
            ("{ graphNode(ref: \"bad\") { ref } }", null),
            ("query($id: ID!) { node(id: $id) { id } }", new { id = badNodeId })
        ];

        var answers = new List<string>();
        foreach (var (query, vars) in asks)
        {
            var body = await site.QueryAsync(query, vars);
            answers.Add($"{Code(body)}: {body?["errors"]?[0]?["message"]?.GetValue<string>()}");
        }

        Assert.True(answers.All(a => a == "REFUSED: the graph is not enabled on this hub (Graph:Enabled)"),
            string.Join(" | ", answers));
    }

    [Fact]
    public async Task GraphWalk_TaskAndFactStates_OneReadEach()
    {
        CountingProxy<IUbtService>? ubtCalls = null;
        CountingProxy<IMemoryService>? memoryCalls = null;
        await using var g = await GraphHub.StartAsync(b =>
        {
            ubtCalls = CountingProxy.Replace<IUbtService>(b.Services);
            memoryCalls = CountingProxy.Replace<IMemoryService>(b.Services);
        });
        await TaskHub.ManyAsync(g.Hub, 5);
        var memory = g.Hub.App.Services.GetRequiredService<IMemoryService>();
        var facts = new List<string>();
        for (var i = 0; i < 3; i++)
            facts.Add(await g.FactAsync(g.Personal, null, FactType.Feedback, $"Stale fact {i}."));
        foreach (var f in facts)
            await memory.MarkStaleAsync([long.Parse(f[7..], CultureInfo.InvariantCulture)], $"reason of {f}",
                ChangeContext.Owner, Ct);
        await g.EdgesAsync(g.Personal,
        [
            .. facts.Select(f => (f, "cites", "doc:hub"))
                .Concat(Enumerable.Range(1, 5).Select(i => ("doc:hub", "names", $"task:DM-{i}")))
        ]);
        using var site = await SiteSession.SignInAsync(g.Hub);
        ubtCalls!.Reset();
        memoryCalls!.Reset();

        var nodes = Data(await WalkAsync(site, "doc:hub"), "graphWalk")["nodes"]!.AsArray()
            .ToDictionary(n => n!["ref"]!.GetValue<string>());

        Assert.Equal(Enumerable.Range(1, 5).Select(i => $"task {i}"),
            Enumerable.Range(1, 5).Select(i => nodes[$"task:DM-{i}"]!["task"]!["title"]!.GetValue<string>()));
        Assert.All(facts, f => Assert.Equal($"reason of {f}", nodes[f]!["fact"]!["staleReason"]!.GetValue<string>()));
        Assert.Equal((1, 0), (ubtCalls["TasksByDisplayIdAsync"], ubtCalls["GetTaskAsync"]));
        Assert.Equal((1, 0), (memoryCalls["StaleReasonsAsync"], memoryCalls["GetFactAsync"]));
    }

    // the path ends are scope-checked again after the search: an end raised to work between the two reads is not answered
    [Fact]
    public async Task GraphPaths_EndRaisedToWorkAfterTheSearch_NotFound()
    {
        RaisingGraph? raising = null;
        await using var g = await GraphHub.StartAsync(b => raising = RaisingGraph.Replace(b.Services));
        await g.EdgesAsync(g.Personal, ("doc:p1", "cites", "doc:w5"));
        using var site = await SiteSession.SignInAsync(g.Hub);
        // positive control: unraised, the path and its end answer in the personal scope
        var before = Data(await site.QueryAsync(PathsQuery, new { a = "doc:p1", b = "doc:w5" }), "graphPaths");
        Assert.Equal(("doc:w5", 1), (before["to"]!["ref"]!.GetValue<string>(), before["paths"]!.AsArray().Count));

        raising!.AfterPaths = inner =>
            inner.UpsertNodesAsync(g.Work, [new NodeDraft(new NodeRef("doc", "w5"), "w5")], ChangeContext.Owner, Ct);
        var body = await site.QueryAsync(PathsQuery, new { a = "doc:p1", b = "doc:w5" });
        raising.AfterPaths = null;

        Assert.Equal("NOT_FOUND", Code(body));
        Assert.Null(body?["data"]);
        // the premise: the end is a work node now, which the personal scope does not see
        Assert.Null((await site.QueryAsync(NodeQuery, new { r = "doc:w5" }))!["data"]!["graphNode"]);
        Assert.Equal("doc:w5",
            Data(await site.QueryAsync(NodeQuery, new { r = "doc:w5", s = Wk }), "graphNode")["ref"]!
                .GetValue<string>());
    }
}
