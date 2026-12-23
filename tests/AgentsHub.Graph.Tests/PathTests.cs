using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Persistence;

namespace AgentsHub.Graph.Tests;

/// <summary>Independent shortest paths with scope and admit filter.</summary>
public class PathTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static NodeRef N(string key)
    {
        return new NodeRef(NodeKinds.Doc, key);
    }

    private static AdmitNodes Refuse(params string[] keys)
    {
        return (nodes, _) =>
            Task.FromResult<IReadOnlySet<long>>(nodes.Where(n => !keys.Contains(n.Ref.Key)).Select(n => n.Id)
                .ToHashSet());
    }

    private static Task<EdgeDiff> EdgesAsync(GraphTestHost h, string source, params EdgeDraft[] edges)
    {
        return h.Graph.ReplaceEdgesAsync(h.Personal, "parser:test", source, edges, ChangeContext.Hub, None);
    }

    private static EdgeDraft E(string from, string to, string kind = EdgeKinds.Cites)
    {
        return new EdgeDraft(N(from), kind, N(to));
    }

    private static List<string> Route(GraphPathView p)
    {
        return [.. p.Nodes.Select(n => n.Ref.Key)];
    }

    [Fact]
    public async Task Path_ThreeShortest_ShortestFirst()
    {
        await using var h = await GraphTestHost.CreateAsync();
        // a-m-b (2); a-p1-p2-b and a-q1-q2-b (3, some edges against the walk's direction); a-m-z-b shares m
        await EdgesAsync(h, "/routes.md", E("a", "m"), E("m", "b"), E("a", "p1"), E("p2", "p1", EdgeKinds.LinksTo),
            E("p2", "b"),
            E("q1", "a", EdgeKinds.Holds), E("q1", "q2"), E("b", "q2", EdgeKinds.Names), E("m", "z"), E("z", "b"));
        var set = await h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None);
        Assert.Equal([2, 3, 3], set.Paths.Select(p => p.Edges.Count));
        Assert.Equal(["a", "m", "b"], Route(set.Paths[0]));
        Assert.Equal([["a", "p1", "p2", "b"], ["a", "q1", "q2", "b"]],
            set.Paths.Skip(1).Select(Route).OrderBy(r => r[1], StringComparer.Ordinal));
        Assert.DoesNotContain(set.Paths, p => Route(p).Contains("z"));
        Assert.All(set.Paths, p => Assert.Equal(p.Nodes.Count - 1, p.Edges.Count));
        // each step's edge joins the two nodes it lies between, in either direction
        Assert.All(set.Paths, p => Assert.All(Enumerable.Range(0, p.Edges.Count), i =>
            Assert.Equal(new[] { $"{p.Nodes[i].Ref}", $"{p.Nodes[i + 1].Ref}" }.Order(StringComparer.Ordinal),
                new[] { $"{p.Edges[i].From}", $"{p.Edges[i].To}" }.Order(StringComparer.Ordinal))));
        Assert.Empty(set.Others);
        Assert.Single((await h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None, maxPaths: 1)).Paths);
    }

    [Fact]
    public async Task Path_SecondEdgeBetweenTheSameNodes_NotASecondPath()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await EdgesAsync(h, "/two.md", E("a", "b"), E("a", "b", EdgeKinds.Names));
        var set = await h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None);
        var path = Assert.Single(set.Paths);
        Assert.Equal(["a", "b"], Route(path));
        Assert.Equal(EdgeKinds.Cites, Assert.Single(path.Edges).Kind);
        Assert.Equal(EdgeKinds.Names, Assert.Single(set.Others).Kind);
    }

    [Fact]
    public async Task Path_NoneWithinSixSteps_Empty()
    {
        await using var h = await GraphTestHost.CreateAsync();
        // a - n1 - ... - n6 - b: seven steps; a - n1 - ... - n6: six
        string[] chain = ["a", "n1", "n2", "n3", "n4", "n5", "n6", "b"];
        await EdgesAsync(h, "/chain.md", [.. chain.Zip(chain.Skip(1)).Select(p => E(p.First, p.Second))]);
        var none = await h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None);
        Assert.Empty(none.Paths);
        Assert.Empty(none.Others);
        Assert.Equal(6,
            Assert.Single((await h.Graph.PathsAsync(N("a"), N("n6"), [h.Personal], None)).Paths).Edges.Count);
        Assert.Empty((await h.Graph.PathsAsync(N("a"), N("n3"), [h.Personal], None, 2)).Paths);
        Assert.Single((await h.Graph.PathsAsync(N("a"), N("n3"), [h.Personal], None, 3)).Paths);
    }

    [Fact]
    public async Task Path_SameNode_Refused()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await EdgesAsync(h, "/x.md", E("a", "b"));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.PathsAsync(N("a"), N("a"), [h.Personal], None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None, 7));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None, 0));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None, maxPaths: 4));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None, maxPaths: 0));
        await Assert.ThrowsAsync<NotFoundException>(() => h.Graph.PathsAsync(N("a"), N("zz"), [h.Personal], None));
    }

    [Fact]
    public async Task Path_SameNodeByCasing_Refused()
    {
        Assert.SkipUnless(PathKeys.IgnoreCase, "path keys ignore case on Windows only");
        await using var h = await GraphTestHost.CreateAsync();
        NodeRef file = new(NodeKinds.File, "Z:/repo/A.md"), other = new(NodeKinds.File, "Z:/repo/b.md");
        await EdgesAsync(h, "/case.md", new EdgeDraft(file, EdgeKinds.Cites, other));
        // two refs that differ only in casing name one node
        Assert.Equal((await h.Graph.NodeAsync(file, None))!.Id,
            (await h.Graph.NodeAsync(file with { Key = "z:/REPO/a.md" }, None))!.Id);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.PathsAsync(file, file with { Key = "z:/REPO/a.md" }, [h.Personal], None));
        Assert.Single((await h.Graph.PathsAsync(file with { Key = "z:/REPO/a.md" }, other, [h.Personal], None)).Paths);
    }

    [Fact]
    public async Task Path_OtherOrgNode_NotWalked()
    {
        await using var h = await GraphTestHost.CreateAsync();
        // a - w - b through a work node; a - c - d - b personal; a work-class edge a - b between two personal nodes
        await EdgesAsync(h, "/home.md", E("a", "w"), E("w", "b"), E("a", "c"), E("c", "d"), E("d", "b"));
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:test", "/work.md", [E("a", "b", EdgeKinds.LinksTo)],
            ChangeContext.Hub, None);
        await h.Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<GraphDbContext>();
            db.Nodes.Single(n => n.Key == "w").OrgId = h.Work;
            return await db.SaveChangesAsync(ct);
        }, None);
        var personal = await h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None);
        Assert.Equal([["a", "c", "d", "b"]], personal.Paths.Select(Route));
        Assert.DoesNotContain(personal.Others, e => e.OrgId == h.Work);
        var both = await h.Graph.PathsAsync(N("a"), N("b"), [h.Personal, h.Work], None);
        Assert.Equal([["a", "b"], ["a", "w", "b"], ["a", "c", "d", "b"]], both.Paths.Select(Route));
        var hidden =
            await Assert.ThrowsAsync<NotFoundException>(() => h.Graph.PathsAsync(N("a"), N("w"), [h.Personal], None));
        var missing =
            await Assert.ThrowsAsync<NotFoundException>(() => h.Graph.PathsAsync(N("a"), N("zz"), [h.Personal], None));
        Assert.Equal(missing.Message.Replace("zz", "w", StringComparison.Ordinal), hidden.Message);
        await Assert.ThrowsAsync<NotFoundException>(() => h.Graph.PathsAsync(N("w"), N("a"), [h.Personal], None));
    }

    [Fact]
    public async Task Path_RefusedEnd_NotFound()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await EdgesAsync(h, "/x.md", E("a", "b"));
        var refused = await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None, admit: Refuse("b")));
        var missing =
            await Assert.ThrowsAsync<NotFoundException>(() => h.Graph.PathsAsync(N("a"), N("zz"), [h.Personal], None));
        Assert.Equal(missing.Message.Replace("zz", "b", StringComparison.Ordinal), refused.Message);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None, admit: Refuse("a")));
        Assert.Single((await h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None, admit: Refuse("other"))).Paths);
    }

    [Fact]
    public async Task Path_NotThroughRefusedNode()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await EdgesAsync(h, "/x.md", E("a", "r"), E("r", "b"), E("a", "c"), E("c", "d"), E("d", "b"), E("r", "c"));
        var set = await h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None, admit: Refuse("r"));
        Assert.Equal([["a", "c", "d", "b"]], set.Paths.Select(Route));
        Assert.DoesNotContain(set.Others, e => e.From.Key == "r" || e.To.Key == "r");
        Assert.Equal(["a", "r", "b"], Route((await h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None)).Paths[0]));
    }

    [Fact]
    public async Task Path_TieBySmallestIds_Deterministic()
    {
        await using var h = await GraphTestHost.CreateAsync();
        // x is created before y: the smaller id; both routes have two steps
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(N("x"), "x"), new NodeDraft(N("y"), "y")],
            ChangeContext.Hub, None);
        await EdgesAsync(h, "/tie.md", E("a", "y"), E("y", "b"), E("x", "b"), E("a", "x"));
        var one = await h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None, maxPaths: 1);
        Assert.Equal(["a", "x", "b"], Route(Assert.Single(one.Paths)));
        var all = await h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None);
        Assert.Equal([["a", "x", "b"], ["a", "y", "b"]], all.Paths.Select(Route));
        var again = await h.Graph.PathsAsync(N("a"), N("b"), [h.Personal], None);
        Assert.Equal(all.Paths.Select(p => p.Edges.Select(e => e.Id).ToList()),
            again.Paths.Select(p => p.Edges.Select(e => e.Id).ToList()));
        // from the other end: the same middle node
        Assert.Equal(["b", "x", "a"],
            Route(Assert.Single((await h.Graph.PathsAsync(N("b"), N("a"), [h.Personal], None, maxPaths: 1)).Paths)));
    }
}
