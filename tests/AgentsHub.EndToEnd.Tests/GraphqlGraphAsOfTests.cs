using System.Globalization;
using System.Text.Json.Nodes;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using static AgentsHub.EndToEnd.Tests.GraphqlGraphKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The graph walk as of an instant; each test moves its own hub's clock.</summary>
public sealed class GraphqlGraphAsOfTests
{
    private const string WalkAsOf =
        "query($f: String!, $s: GraphScopeInput, $at: DateTime) { graphWalk(focus: $f, mode: NEIGHBOURHOOD, depth: 1, scope: $s, asOf: $at) "
        + "{ nodes { ref } edges { id } edgesTotal asOf { at addedNodes removedNodes addedEdges removedEdges atLeast before after } } }";

    private static DateTimeOffset Ms(DateTimeOffset t)
    {
        return DateTimeOffset.FromUnixTimeMilliseconds(t.ToUnixTimeMilliseconds());
    }

    private static List<DateTimeOffset> Instants(JsonNode? list)
    {
        return
        [
            .. list!.AsArray().Select(i =>
                DateTimeOffset.Parse(i!.GetValue<string>(), CultureInfo.InvariantCulture))
        ];
    }

    [Fact]
    public async Task GraphWalk_AsOf_CountsAddedAndRemovedSince()
    {
        await using var g = await GraphHub.StartAsync();
        await g.SlotAsync(g.Personal, "ab", ("doc:a", "names", "doc:b"));
        var t0 = g.Tick();
        await g.SlotAsync(g.Personal, "ac", ("doc:a", "names", "doc:c"));
        var t1 = g.Tick();
        await g.SlotAsync(g.Personal, "ab");
        var t2 = g.Tick();
        using var site = await SiteSession.SignInAsync(g.Hub);

        var then = Data(await site.QueryAsync(WalkAsOf, new { f = "doc:a", at = t0.AddSeconds(1) }), "graphWalk");
        var now = Data(await site.QueryAsync(WalkAsOf, new { f = "doc:a" }), "graphWalk");

        Assert.Equal(["doc:a", "doc:b"], Refs(then["nodes"]));
        Assert.Equal(1, then["edgesTotal"]!.GetValue<int>());
        var asOf = then["asOf"]!;
        Assert.Equal((1, 1, 1, 1), (asOf["addedNodes"]!.GetValue<int>(), asOf["removedNodes"]!.GetValue<int>(),
            asOf["addedEdges"]!.GetValue<int>(),
            asOf["removedEdges"]!.GetValue<int>()));
        Assert.False(asOf["atLeast"]!.GetValue<bool>());
        Assert.Equal([Ms(t1), Ms(t2)], Instants(asOf["after"]));
        Assert.Equal([Ms(t0)], Instants(asOf["before"]));
        Assert.Null(now["asOf"]);
        Assert.Equal(["doc:a", "doc:c"], Refs(now["nodes"]));
    }

    // the server prints instants to the millisecond: one sent back must draw the graph with that change
    [Fact]
    public async Task GraphWalk_AsOf_TheNextInstantAsPrinted_ShowsItsChange()
    {
        await using var g = await GraphHub.StartAsync();
        g.Hub.Time.Advance(TimeSpan.FromMilliseconds(635));
        await g.SlotAsync(g.Personal, "ab", ("doc:a", "names", "doc:b"));
        var t0 = g.Tick();
        g.Hub.Time.Advance(TimeSpan.FromMilliseconds(271));
        await g.SlotAsync(g.Personal, "ac", ("doc:a", "names", "doc:c"));
        g.Tick();
        using var site = await SiteSession.SignInAsync(g.Hub);

        var then = Data(await site.QueryAsync(WalkAsOf, new { f = "doc:a", at = t0.AddSeconds(1) }), "graphWalk");
        var next = then["asOf"]!["after"]![0]!.GetValue<string>();
        var stepped = Data(await site.QueryAsync(WalkAsOf, new { f = "doc:a", at = next }), "graphWalk");
        var back = stepped["asOf"]!["before"]![0]!.GetValue<string>();
        var previous = Data(await site.QueryAsync(WalkAsOf, new { f = "doc:a", at = back }), "graphWalk");

        Assert.Equal(["doc:a", "doc:b"], Refs(then["nodes"]));
        // at the instant of the change the picture holds it, and nothing was added since
        Assert.Equal(["doc:a", "doc:b", "doc:c"], Refs(stepped["nodes"]));
        Assert.Equal((0, 0),
            (stepped["asOf"]!["addedNodes"]!.GetValue<int>(), stepped["asOf"]!["addedEdges"]!.GetValue<int>()));
        // the step back lands on the first link's instant, which shows the first link
        Assert.Equal(Ms(t0), Instants(stepped["asOf"]!["before"])[0]);
        Assert.Equal(["doc:a", "doc:b"], Refs(previous["nodes"]));
    }

    // the task-link mirror writes a new end's node a few milliseconds before its edge: "Next change" must not stop there
    [Fact]
    public async Task GraphWalk_AsOf_NodeWrittenBeforeItsEdge_TheStepLandsOnTheEdge()
    {
        await using var g = await GraphHub.StartAsync();
        await g.EdgesAsync(g.Personal, ("doc:a", "names", "doc:b"));
        var t0 = g.Tick();
        g.Hub.Time.Advance(TimeSpan.FromMilliseconds(635));
        await g.NodesAsync(g.Personal, "doc:c");
        g.Hub.Time.Advance(TimeSpan.FromMilliseconds(3));
        var linked = g.Hub.Time.GetUtcNow();
        await g.EdgesAsync(g.Personal, ("doc:a", "names", "doc:c"));
        g.Tick();
        using var site = await SiteSession.SignInAsync(g.Hub);

        var then = Data(await site.QueryAsync(WalkAsOf, new { f = "doc:a", at = t0.AddSeconds(1) }), "graphWalk");
        var next = then["asOf"]!["after"]![0]!.GetValue<string>();
        var stepped = Data(await site.QueryAsync(WalkAsOf, new { f = "doc:a", at = next }), "graphWalk");

        Assert.Equal(["doc:a", "doc:b"], Refs(then["nodes"]));
        Assert.Equal(Ms(linked), Instants(then["asOf"]!["after"])[0]);
        Assert.Equal(["doc:a", "doc:b", "doc:c"], Refs(stepped["nodes"]));
        // and back: never onto the node's own row, 3 ms before its edge, where the next step back would change nothing
        var back = stepped["asOf"]!["before"]![0]!.GetValue<string>();
        Assert.Equal(Ms(t0), Instants(stepped["asOf"]!["before"])[0]);
        Assert.Equal(["doc:a", "doc:b"],
            Refs(Data(await site.QueryAsync(WalkAsOf, new { f = "doc:a", at = back }), "graphWalk")["nodes"]));
    }

    [Fact]
    public async Task GraphWalk_AsOf_NowWorkNode_NotReturnedNorCounted()
    {
        await using var g = await GraphHub.StartAsync();
        await g.SlotAsync(g.Personal, "f", ("doc:f", "cites", "task:WK-5"), ("doc:f", "names", "doc:g"));
        var t0 = g.Tick();
        await g.SlotAsync(g.Personal, "f", ("doc:f", "names", "doc:g"));
        g.Tick();
        await g.NodesAsync(g.Work, "task:WK-5");
        var raisedAt = g.Hub.Time.GetUtcNow();
        g.Tick();
        using var site = await SiteSession.SignInAsync(g.Hub);

        var then = Data(await site.QueryAsync(WalkAsOf, new { f = "doc:f", at = t0.AddSeconds(1) }), "graphWalk");

        Assert.Equal(["doc:f", "doc:g"], Refs(then["nodes"]));
        Assert.Equal(1, then["edgesTotal"]!.GetValue<int>());
        var asOf = then["asOf"]!;
        Assert.Equal((0, 0, 0, 0), (asOf["addedNodes"]!.GetValue<int>(), asOf["removedNodes"]!.GetValue<int>(),
            asOf["addedEdges"]!.GetValue<int>(),
            asOf["removedEdges"]!.GetValue<int>()));
        Assert.DoesNotContain(Ms(raisedAt), Instants(asOf["after"]));
        Assert.DoesNotContain("WK-5", then.ToJsonString(), StringComparison.Ordinal);
        // positive control: the work project's scope sees the node then, and its edge removed since
        var scoped = Data(await site.QueryAsync(WalkAsOf, new { f = "doc:f", s = Wk, at = t0.AddSeconds(1) }),
            "graphWalk");
        Assert.Contains("task:WK-5", Refs(scoped["nodes"]));
        Assert.Equal((1, 1),
            (scoped["asOf"]!["removedNodes"]!.GetValue<int>(), scoped["asOf"]!["removedEdges"]!.GetValue<int>()));
    }

    [Fact]
    public async Task GraphWalk_AsOf_TaskTitleAndStatusAsThen()
    {
        await using var g = await GraphHub.StartAsync();
        var ubt = TaskHub.Ubt(g.Hub);
        var task = await ubt.CreateTaskAsync(new NewTask("DM", "Old title"), ChangeContext.Owner, Ct);
        await g.SlotAsync(g.Personal, "n", ("doc:n", "cites", "task:DM-1"));
        var t0 = g.Tick();
        await ubt.UpdateTaskAsync(TaskRef.Parse("DM-1"), new TaskPatch("New title"), task.Revision, ChangeContext.Owner,
            Ct);
        await ubt.SetStatusAsync(TaskRef.Parse("DM-1"), ItemStatus.Done, null, null, ChangeContext.Owner, Ct);
        g.Tick();
        using var site = await SiteSession.SignInAsync(g.Hub);
        const string Q =
            "query($at: DateTime) { graphWalk(focus: \"doc:n\", mode: NEIGHBOURHOOD, depth: 1, asOf: $at) { nodes { ref task { title status } } } }";

        static JsonNode TaskOf(JsonNode walk)
        {
            return walk["nodes"]!.AsArray().Single(n => n!["ref"]!.GetValue<string>() == "task:DM-1")!["task"]!;
        }

        var then = TaskOf(Data(await site.QueryAsync(Q, new { at = t0.AddSeconds(1) }), "graphWalk"));
        var now = TaskOf(Data(await site.QueryAsync(Q, new { }), "graphWalk"));

        Assert.Equal(("Old title", "open"), (then["title"]!.GetValue<string>(), then["status"]!.GetValue<string>()));
        Assert.Equal(("New title", "done"), (now["title"]!.GetValue<string>(), now["status"]!.GetValue<string>()));
    }

    [Fact]
    public async Task GraphWalk_AsOf_CappedWalk_CountsAtLeast()
    {
        await using var g = await GraphHub.StartAsync();
        await g.SlotAsync(g.Personal, "many",
            [.. Enumerable.Range(0, 1001).Select(i => ("doc:hub", "names", $"doc:m{i:D4}"))]);
        var t0 = g.Tick();
        await g.SlotAsync(g.Personal, "late", ("doc:hub", "names", "doc:late"));
        g.Tick();
        using var site = await SiteSession.SignInAsync(g.Hub);

        var then = Data(await site.QueryAsync(WalkAsOf, new { f = "doc:hub", at = t0.AddSeconds(1) }), "graphWalk");

        Assert.Equal(1001, then["nodes"]!.AsArray().Count);
        Assert.True(then["asOf"]!["atLeast"]!.GetValue<bool>());
    }
}
