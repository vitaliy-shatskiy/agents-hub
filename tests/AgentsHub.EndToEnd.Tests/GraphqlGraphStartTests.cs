using AgentsHub.Memory.Domain;
using static AgentsHub.EndToEnd.Tests.GraphqlGraphKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary><c>graphStart</c>: the Graph page's first nodes, and what tells an empty graph from a switched-off one.</summary>
public sealed class GraphqlGraphStartTests
{
    private const string Start =
        "query($s: GraphScopeInput) { graphStart(scope: $s) { ref label task { title } } }";

    [Fact]
    public async Task GraphStart_GraphOff_Null()
    {
        await using var hub = await TaskHub.StartAsync();
        using var site = await SiteSession.SignInAsync(hub);

        var body = await site.QueryAsync(Start);

        Assert.Null(body?["errors"]);
        Assert.Null(body!["data"]!["graphStart"]);
    }

    [Fact]
    public async Task GraphStart_EmptyThenNewestFirst_TasksBeforeFiles_AtMostSix()
    {
        await using var g = await GraphHub.StartAsync();
        using var site = await SiteSession.SignInAsync(g.Hub);
        Assert.Empty(Data(await site.QueryAsync(Start), "graphStart").AsArray());

        await g.NodesAsync(g.Personal, "doc:readme", "file:a.cs", "file:b.cs");
        Assert.Equal(["file:b.cs", "file:a.cs", "doc:readme"], Refs(Data(await site.QueryAsync(Start), "graphStart")));

        await TaskHub.ManyAsync(g.Hub, 7);
        await g.NodesAsync(g.Personal, [.. Enumerable.Range(1, 7).Select(i => $"task:DM-{i}")]);
        Assert.Equal(["task:DM-7", "task:DM-6", "task:DM-5", "task:DM-4", "task:DM-3", "task:DM-2"],
            Refs(Data(await site.QueryAsync(Start), "graphStart")));
    }

    [Fact]
    public async Task GraphStart_NewestPageNotAdmitted_FindsTheOlderNode()
    {
        await using var g = await GraphHub.StartAsync();
        var fact = await g.FactAsync(g.Personal, null, FactType.Project, "Older and visible.");
        // nodes of facts memory does not hold are refused; one more than the page of 100
        await g.NodesAsync(g.Personal, [.. Enumerable.Range(9001, 101).Select(i => $"fact:F-{i}")]);
        using var site = await SiteSession.SignInAsync(g.Hub);

        Assert.Equal([fact], Refs(Data(await site.QueryAsync(Start), "graphStart")));
    }

    /// <summary>At most 20 pages of 100 are read per kind: what lies behind them is not looked for, and the next kind is still read.</summary>
    [Theory]
    [InlineData(1999, true)]
    [InlineData(2000, false)]
    public async Task GraphStart_NodesNotAdmitted_StopsAfterTwentyPagesOfAKind(int refused, bool found)
    {
        await using var g = await GraphHub.StartAsync();
        var fact = await g.FactAsync(g.Personal, null, FactType.Project, "Older and visible.");
        await g.NodesAsync(g.Personal, [.. Enumerable.Range(9001, refused).Select(i => $"fact:F-{i}")]);
        await g.NodesAsync(g.Personal, "file:a.cs");
        using var site = await SiteSession.SignInAsync(g.Hub);

        var refs = Refs(Data(await site.QueryAsync(Start), "graphStart"));

        Assert.Equal(found ? [fact, "file:a.cs"] : ["file:a.cs"], refs);
    }

    // a text that cites DM-99 makes a task node, whether that task exists or not
    [Fact]
    public async Task GraphStart_NodeOfATaskThatDoesNotExist_NotReturned()
    {
        await using var g = await GraphHub.StartAsync();
        await TaskHub.ManyAsync(g.Hub, 1);
        await g.NodesAsync(g.Personal, "file:a.cs", "task:DM-1", "task:DM-99");
        using var site = await SiteSession.SignInAsync(g.Hub);

        Assert.Equal(["task:DM-1", "file:a.cs"], Refs(Data(await site.QueryAsync(Start), "graphStart")));
    }

    // a personal fact must not read as "the graph has data" in a work project's scope
    [Fact]
    public async Task GraphStart_FactTheScopeDoesNotSee_NotReturned()
    {
        await using var g = await GraphHub.StartAsync();
        var fact = await g.FactAsync(g.Personal, null, FactType.Feedback, "Hidden fact.");
        using var site = await SiteSession.SignInAsync(g.Hub);

        Assert.DoesNotContain(fact, Refs(Data(await site.QueryAsync(Start, new { s = Wk }), "graphStart")),
            StringComparer.Ordinal);
        // positive control: the personal scope sees it
        Assert.Contains(fact, Refs(Data(await site.QueryAsync(Start), "graphStart")), StringComparer.Ordinal);
    }
}
