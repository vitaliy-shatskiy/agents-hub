using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Persistence;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AgentsHub.Graph.Tests;

public class NeighborTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static NodeRef N(string key)
    {
        return new NodeRef(NodeKinds.Doc, key);
    }

    /// <summary>a -> b -> c -> d and e -> a, parsed from <c>/chain.md</c>; extra links by an agent.</summary>
    private static async Task<GraphTestHost> ChainAsync(params (string From, string To)[] relates)
    {
        var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal,
            [.. "abcdefgh".Select(c => new NodeDraft(N(c.ToString()), c.ToString()))], ChangeContext.Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:test", "/chain.md",
        [
            new EdgeDraft(N("a"), EdgeKinds.Cites, N("b")), new EdgeDraft(N("b"), EdgeKinds.LinksTo, N("c")),
            new EdgeDraft(N("c"), EdgeKinds.Cites, N("d")),
            new EdgeDraft(N("e"), EdgeKinds.Holds, N("a"))
        ], ChangeContext.Hub, None);
        foreach (var (from, to) in relates)
            await h.Graph.LinkAsync(N(from), EdgeKinds.Relates, N(to), ChangeContext.Hub, None);
        return h;
    }

    [Fact]
    public async Task Hops_1_2_3()
    {
        await using var h = await ChainAsync();
        Assert.Equal(["b", "e"], (await h.Graph.NeighborsAsync(N("a"), 1, null, 50, None)).Select(n => n.Node.Ref.Key),
            StringComparer.Ordinal);
        var two = await h.Graph.NeighborsAsync(N("a"), 2, null, 50, None);
        Assert.Equal([("b", 1), ("e", 1), ("c", 2)], two.Select(n => (n.Node.Ref.Key, n.Hops)));
        Assert.Equal(["cites>", "links-to>"], two[2].Path);
        Assert.Equal(["<holds"], two[1].Path);
        Assert.Equal(("parser:test", "/chain.md"), (two[2].Origin, two[2].SourcePath));
        Assert.Equal("d", (await h.Graph.NeighborsAsync(N("a"), 3, null, 50, None))[^1].Node.Ref.Key);
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.NeighborsAsync(N("a"), 4, null, 50, None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.NeighborsAsync(N("a"), 0, null, 50, None));
        await Assert.ThrowsAsync<NotFoundException>(() => h.Graph.NeighborsAsync(N("zz"), 1, null, 50, None));
    }

    [Fact]
    public async Task Direction_OutInBoth()
    {
        await using var h = await ChainAsync();
        Assert.Equal(["b", "c", "d"],
            (await h.Graph.NeighborsAsync(N("a"), 3, null, 50, None, WalkDirection.Out)).Select(n => n.Node.Ref.Key),
            StringComparer.Ordinal);
        Assert.Equal(["e"],
            (await h.Graph.NeighborsAsync(N("a"), 3, null, 50, None, WalkDirection.In)).Select(n => n.Node.Ref.Key),
            StringComparer.Ordinal);
        Assert.Equal(["b", "a", "e"],
            (await h.Graph.NeighborsAsync(N("c"), 3, null, 50, None, WalkDirection.In)).Select(n => n.Node.Ref.Key),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task Cycle_Terminates()
    {
        await using var h = await ChainAsync(("d", "a"), ("c", "a"), ("a", "a"));
        var all = await h.Graph.NeighborsAsync(N("a"), 3, null, 200, None);
        Assert.Equal(all.Count, all.Select(n => n.Node.Id).Distinct().Count()); // each node once
        Assert.DoesNotContain(all, n => string.Equals(n.Node.Ref.Key, "a", StringComparison.Ordinal));
        var d = all.Single(n => string.Equals(n.Node.Ref.Key, "d", StringComparison.Ordinal));
        Assert.Equal(1, d.Hops);
        Assert.Equal(["<relates"], d.Path);
    }

    [Fact]
    public async Task KindsFilter()
    {
        await using var h = await ChainAsync();
        var cites = await h.Graph.NeighborsAsync(N("a"), 3, [EdgeKinds.Cites], 50, None);
        Assert.Equal(["b"], cites.Select(n => n.Node.Ref.Key), StringComparer.Ordinal); // b -links-to-> c is not walked
        var two = await h.Graph.NeighborsAsync(N("b"), 3, [EdgeKinds.LinksTo, EdgeKinds.Cites], 50, None);
        Assert.Equal(["a", "c", "d"], two.Select(n => n.Node.Ref.Key), StringComparer.Ordinal);
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.NeighborsAsync(N("a"), 1, ["no-such"], 50, None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.NeighborsAsync(N("a"), 1, [], 50, None));
    }

    [Fact]
    public async Task Limit_Bounded_KeepsTheNearest()
    {
        await using var h = await ChainAsync(("a", "f"), ("a", "g"), ("a", "h"));
        var two = await h.Graph.NeighborsAsync(N("a"), 3, null, 2, None);
        Assert.Equal(2, two.Count);
        Assert.All(two, n => Assert.Equal(1, n.Hops));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.NeighborsAsync(N("a"), 1, null, 201, None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.NeighborsAsync(N("a"), 1, null, 0, None));
    }

    [Fact]
    public async Task RemovedEdge_NotWalked()
    {
        await using var h = await ChainAsync();
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:test", "/chain.md",
        [
            new EdgeDraft(N("b"), EdgeKinds.LinksTo, N("c")), new EdgeDraft(N("c"), EdgeKinds.Cites, N("d")),
            new EdgeDraft(N("e"), EdgeKinds.Holds, N("a"))
        ], ChangeContext.Hub, None);
        Assert.Equal(["e"], (await h.Graph.NeighborsAsync(N("a"), 3, null, 50, None)).Select(n => n.Node.Ref.Key),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task DenseGraph_ThreeHops_CostFollowsEdgesNotPaths()
    {
        await using var h = await GraphTestHost.CreateAsync();
        // 40 files each citing the same 40 decisions: 80 nodes, 1,600 edges, about 2.5 million simple paths of length 3
        var edges = new List<EdgeDraft>();
        for (var f = 0; f < 40; f++)
            for (var d = 0; d < 40; d++)
                edges.Add(new EdgeDraft(new NodeRef(NodeKinds.File, $"/f{f}.md"), EdgeKinds.Cites,
                    new NodeRef(NodeKinds.Decision, $"D{d}")));
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:decisions", "/all", edges, ChangeContext.Hub, None);
        var rows = new MaterializedRows();
        var graph = new GraphService(h.Db.Writer, new HubReader(h.Db.Options, null, [rows]), h.Ubt);
        var all = await graph.NeighborsAsync(new NodeRef(NodeKinds.Decision, "D0"), 3, null, 200, None);
        // level by level, an edge is read at most once from each end; a node once as the start and once as a result
        Assert.InRange(rows.Count, all.Count, 2 * edges.Count + 1 + all.Count);
        Assert.Equal(79, all.Count);
    }

    private sealed class MaterializedRows : IMaterializationInterceptor
    {
        private int _count;
        public int Count => Volatile.Read(ref _count);

        public object InitializedInstance(MaterializationInterceptionData materializationData, object entity)
        {
            Interlocked.Increment(ref _count);
            return entity;
        }
    }

    /// <summary>
    ///     Personal a -> b, a -> w -> x, c -> d; a work edge a -> c (only the edge filter hides c); w is then a work node
    ///     (only the node filter hides it).
    /// </summary>
    private static async Task<GraphTestHost> TwoOrganisationsAsync()
    {
        var h = await GraphTestHost.CreateAsync();
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:test", "/home.md",
        [
            new EdgeDraft(N("a"), EdgeKinds.Cites, N("b")), new EdgeDraft(N("a"), EdgeKinds.Cites, N("w")),
            new EdgeDraft(N("w"), EdgeKinds.Cites, N("x")), new EdgeDraft(N("c"), EdgeKinds.Cites, N("d"))
        ], ChangeContext.Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:test", "/work.md",
            [new EdgeDraft(N("a"), EdgeKinds.LinksTo, N("c"))], ChangeContext.Hub, None);
        await h.Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<GraphDbContext>();
            db.Nodes.Single(n => n.Key == "w").OrgId = h.Work;
            return await db.SaveChangesAsync(ct);
        }, None);
        return h;
    }

    [Fact]
    public async Task Orgs_ANodeOrAnEdgeOfAnotherOrganisation_IsNeitherShownNorWalkedThrough()
    {
        await using var h = await TwoOrganisationsAsync();

        // c is behind a work edge, w is a work node, d and x lie only behind them
        Assert.Equal(["b"],
            (await h.Graph.NeighborsAsync(N("a"), 3, null, 50, None, orgs: [h.Personal])).Select(n => n.Node.Ref.Key),
            StringComparer.Ordinal);
        Assert.Equal(["b", "w", "c", "x", "d"],
            (await h.Graph.NeighborsAsync(N("a"), 3, null, 50, None, orgs: [h.Personal, h.Work])).Select(n =>
                n.Node.Ref.Key), StringComparer.Ordinal);
        // no organisations given is the hub's own readers': everything
        Assert.Equal(["b", "w", "c", "x", "d"],
            (await h.Graph.NeighborsAsync(N("a"), 3, null, 50, None)).Select(n => n.Node.Ref.Key),
            StringComparer.Ordinal);
        // a start node of another organisation is said as a node that does not exist
        var hidden = await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Graph.NeighborsAsync(N("w"), 1, null, 50, None, orgs: [h.Personal]));
        var none = await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Graph.NeighborsAsync(N("zz"), 1, null, 50, None, orgs: [h.Personal]));
        Assert.Equal(none.Message.Replace("zz", "w", StringComparison.Ordinal), hidden.Message);
        // the work organisation alone: its own node, never the personal ones around it
        Assert.Empty(await h.Graph.NeighborsAsync(N("w"), 3, null, 50, None, orgs: [h.Work]));
    }

    /// <summary>The smallest predecessor id wins, then the smallest edge id: fixed by the data, not by row order.</summary>
    [Fact]
    public async Task Neighbors_NodeReachedTwiceInALevel_FromTheSmallestPredecessorThenTheSmallestEdge()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal,
            [.. "abcdf".Select(c => new NodeDraft(N(c.ToString()), c.ToString()))], ChangeContext.Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:test", "/first.md",
        [
            new EdgeDraft(N("a"), EdgeKinds.Cites, N("b")), new EdgeDraft(N("a"), EdgeKinds.Cites, N("c")),
            new EdgeDraft(N("c"), EdgeKinds.Cites, N("d")), new EdgeDraft(N("a"), EdgeKinds.Cites, N("f"))
        ], ChangeContext.Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:test", "/second.md",
            [new EdgeDraft(N("b"), EdgeKinds.LinksTo, N("d")), new EdgeDraft(N("a"), EdgeKinds.LinksTo, N("f"))],
            ChangeContext.Hub, None);

        var all = await h.Graph.NeighborsAsync(N("a"), 2, null, 50, None, WalkDirection.Out);

        Assert.Equal([("b", 1), ("c", 1), ("f", 1), ("d", 2)], all.Select(n => (n.Node.Ref.Key, n.Hops)));
        var d = all.Single(n => string.Equals(n.Node.Ref.Key, "d", StringComparison.Ordinal));
        Assert.Equal(["cites>", "links-to>"], d.Path);
        Assert.Equal("/second.md", d.SourcePath);
        var f = all.Single(n => string.Equals(n.Node.Ref.Key, "f", StringComparison.Ordinal));
        Assert.Equal(["cites>"], f.Path);
        Assert.Equal("/first.md", f.SourcePath);
    }

    /// <summary>A start given twice is one start; two edges of one level: the first in id order.</summary>
    [Fact]
    public async Task NeighborsOfAny_RepeatedStartAndTwoEdges_OnceFromTheFirstEdge()
    {
        await using var h = await ChainAsync();
        string[] kinds = [EdgeKinds.Cites, EdgeKinds.LinksTo, EdgeKinds.Holds];
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:test", "/later.md",
            [new EdgeDraft(N("a"), EdgeKinds.LinksTo, N("b"))], ChangeContext.Hub, None);

        var once = await h.Graph.NeighborsOfAnyAsync([N("a")], 2, kinds, 50, None);
        var twice = await h.Graph.NeighborsOfAnyAsync([N("a"), N("a"), N("e")], 2, kinds, 50, None);

        Assert.Equal([("b", 1), ("e", 1), ("c", 2)], once.Select(n => (n.Node.Ref.Key, n.Hops)));
        Assert.Equal("/chain.md", once[0].SourcePath); // a -cites-> b was written before a -links-to-> b
        Assert.Equal([("b", 1), ("c", 2)], twice.Select(n => (n.Node.Ref.Key, n.Hops)));
    }

    [Fact]
    public async Task NeighborsOfAny_SeveralStarts_EachNodeOnceAtItsFewestHopsFromTheNearestStart()
    {
        await using var h = await ChainAsync();
        string[] kinds = [EdgeKinds.Cites, EdgeKinds.LinksTo, EdgeKinds.Holds];

        // a: b, e at 1 and c at 2; d: c at 1. Together c is one hop away, the starts are not returned, an unknown start is skipped
        var both = await h.Graph.NeighborsOfAnyAsync([N("a"), N("d"), N("zz")], 2, kinds, 50, None);
        Assert.Equal([("b", 1), ("c", 1), ("e", 1)], both.Select(n => (n.Node.Ref.Key, n.Hops)));
        // what one start alone gives is what the single walk gives
        Assert.Equal((await h.Graph.NeighborsAsync(N("a"), 3, kinds, 50, None)).Select(n => (n.Node.Ref.Key, n.Hops)),
            (await h.Graph.NeighborsOfAnyAsync([N("a")], 3, kinds, 50, None)).Select(n => (n.Node.Ref.Key, n.Hops)));
        Assert.Equal(["b", "c"],
            (await h.Graph.NeighborsOfAnyAsync([N("a"), N("d")], 2, kinds, 2, None))
            .Select(n => n.Node.Ref.Key), StringComparer.Ordinal); // the limit is over all starts
        Assert.Equal(["b"],
            (await h.Graph.NeighborsOfAnyAsync([N("a")], 1, [EdgeKinds.Cites], 50, None))
            .Select(n => n.Node.Ref.Key), StringComparer.Ordinal); // only the kinds given
        Assert.Empty(await h.Graph.NeighborsOfAnyAsync([N("zz")], 2, kinds, 50, None));
        Assert.Empty(await h.Graph.NeighborsOfAnyAsync([], 2, kinds, 50, None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.NeighborsOfAnyAsync([N("a")], 2, [], 50, None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.NeighborsOfAnyAsync([N("a")], 4, kinds, 50, None));
    }
}
