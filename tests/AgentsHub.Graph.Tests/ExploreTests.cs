using System.Diagnostics;
using System.Globalization;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Persistence;

namespace AgentsHub.Graph.Tests;

/// <summary>The explorer's reads: walk, edges among, node edges and find, with an admit filter.</summary>
public class ExploreTests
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

    private static WalkQuery Walk(GraphTestHost h, string start, int depth, int limit = 200, AdmitNodes? admit = null,
        IReadOnlyList<WalkRule>? rules = null)
    {
        return new WalkQuery(N(start), depth, rules, [h.Personal], limit, admit);
    }

    private static List<string> Keys(WalkSet w)
    {
        return [.. w.Nodes.Select(n => n.Node.Ref.Key)];
    }

    [Fact]
    public async Task Walk_SameSetAsNeighbors_WhenEveryKindBoth()
    {
        await using var h = await GraphTestHost.CreateAsync();
        // 400 nodes, 1,200 random edges of four kinds: the limit of 200 cuts inside a level at depth 2 and 3
        var random = new Random(3);
        string[] kinds = [EdgeKinds.Cites, EdgeKinds.LinksTo, EdgeKinds.Holds, EdgeKinds.Names];
        var edges = Enumerable.Range(0, 1200).Select(_ =>
                new EdgeDraft(N($"n{random.Next(400)}"), kinds[random.Next(kinds.Length)], N($"n{random.Next(400)}")))
            .ToArray();
        await EdgesAsync(h, "/random.md", edges);
        foreach (var depth in new[] { 1, 2, 3 })
        {
            var expected =
                await h.Graph.NeighborsAsync(N("n0"), depth, null, 200, None, WalkDirection.Both, [h.Personal]);
            var walk = await h.Graph.WalkAsync(Walk(h, "n0", depth), None);
            Assert.Equal(expected.Select(n => (n.Node.Id, n.Hops)), walk.Nodes.Select(n => (n.Node.Id, n.Hops)));
            Assert.Equal("n0", walk.Start.Ref.Key);
        }
    }

    [Fact]
    public async Task Impact_FollowsAgainstArrow_BlocksAlong()
    {
        await using var h = await GraphTestHost.CreateAsync();
        NodeRef fact = new(NodeKinds.Fact, "F-1"),
            file = new(NodeKinds.File, "/a.cs"),
            hook = new(NodeKinds.Hook, "pre"),
            script = new(NodeKinds.Script, "s.ps1");
        NodeRef x = new(NodeKinds.Task, "DEMO-1"), y = new(NodeKinds.Task, "DEMO-2");
        await EdgesAsync(h, "/impact.md",
            new EdgeDraft(fact, EdgeKinds.Cites, file), new EdgeDraft(hook, EdgeKinds.Runs, script),
            new EdgeDraft(N("a"), EdgeKinds.Holds, N("b")), new EdgeDraft(x, EdgeKinds.Blocks, y),
            new EdgeDraft(file, EdgeKinds.Names, N("named")), new EdgeDraft(N("other"), EdgeKinds.LinksTo, file));
        WalkRule[] impact =
        [
            new(EdgeKinds.Cites, WalkDirection.In), new(EdgeKinds.Runs, WalkDirection.In),
            new(EdgeKinds.Holds, WalkDirection.Out),
            new(EdgeKinds.Blocks, WalkDirection.Out)
        ];

        async Task<List<string>> From(NodeRef start)
        {
            return
            [
                .. (await h.Graph.WalkAsync(new WalkQuery(start, 3, impact, [h.Personal], 50), None)).Nodes.Select(n =>
                    n.Node.Ref.ToString())
            ];
        }

        Assert.Equal(["fact:F-1"], await From(file)); // names and links-to are not in the rules
        Assert.Equal(["hook:pre"], await From(script));
        Assert.Equal(["doc:b"], await From(N("a")));
        Assert.Equal(["task:DEMO-2"], await From(x));
        Assert.Empty(await From(fact)); // cites is followed against its arrow only
        Assert.Empty(await From(y));
        Assert.Empty(await From(N("b")));
    }

    [Fact]
    public async Task Walk_Depth4_ReachesTheFourthLevel()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await EdgesAsync(h, "/chain.md",
            [.. Enumerable.Range(0, 6).Select(i => new EdgeDraft(N($"n{i}"), EdgeKinds.Cites, N($"n{i + 1}")))]);
        var walk = await h.Graph.WalkAsync(Walk(h, "n0", 4), None);
        Assert.Equal([("n1", 1), ("n2", 2), ("n3", 3), ("n4", 4)], walk.Nodes.Select(n => (n.Node.Ref.Key, n.Hops)));
        Assert.False(walk.NodesCapped);
    }

    [Fact]
    public async Task Walk_NodeLimit_NearestFirst_Capped()
    {
        await using var h = await GraphTestHost.CreateAsync();
        // 900 nodes at one hop, 300 at two: 1,200 neighbours
        var edges = Enumerable.Range(0, 900).Select(i => new EdgeDraft(N("hub"), EdgeKinds.Cites, N($"a{i:D4}")))
            .Concat(Enumerable.Range(0, 300).Select(i => new EdgeDraft(N($"a{i:D4}"), EdgeKinds.Cites, N($"b{i:D4}"))))
            .ToArray();
        await EdgesAsync(h, "/big.md", edges);
        var walk = await h.Graph.WalkAsync(Walk(h, "hub", 2, 1000), None);
        Assert.Equal(1000, walk.Nodes.Count);
        Assert.True(walk.NodesCapped);
        Assert.Equal(900, walk.Nodes.Count(n => n.Hops == 1)); // the nearest level complete
        var twoHops = walk.Nodes.Where(n => n.Hops == 2).Select(n => n.Node.Id).ToList();
        Assert.Equal(100, twoHops.Count);
        Assert.Equal(twoHops.Order(), twoHops); // then by id
        var again = await h.Graph.WalkAsync(Walk(h, "hub", 2, 1000), None);
        Assert.Equal(walk.Nodes.Select(n => n.Node.Id), again.Nodes.Select(n => n.Node.Id));
        // the limit met exactly by a full level while the next level holds more: capped; every node returned: not capped
        var exact = await h.Graph.WalkAsync(Walk(h, "hub", 2, 900), None);
        Assert.Equal((900, true), (exact.Nodes.Count, exact.NodesCapped));
        var oneLevel = await h.Graph.WalkAsync(Walk(h, "hub", 1, 1000), None);
        Assert.Equal((900, false), (oneLevel.Nodes.Count, oneLevel.NodesCapped));
    }

    /// <summary>A wall-clock budget, run alone (explicit), never in the regular runs.</summary>
    [Fact(Explicit = true)]
    public async Task Walk_Budget_20kGraph()
    {
        await using var h = await GraphTestHost.CreateAsync();
        // 20,000 nodes and 60,000 edges in one write; hub cites 3,000 of them
        var random = new Random(7);
        var edges = new List<EdgeDraft>(60_000);
        edges.AddRange(Enumerable.Range(1, 3000).Select(i => new EdgeDraft(N("n0"), EdgeKinds.Cites, N($"n{i}"))));
        var pairs = new HashSet<(int, int)>();
        while (edges.Count < 60_000)
        {
            var (from, to) = (random.Next(1, 20_000), random.Next(1, 20_000));
            if (pairs.Add((from, to)))
                edges.Add(new EdgeDraft(N($"n{from}"), EdgeKinds.LinksTo, N($"n{to}")));
        }

        await EdgesAsync(h, "/budget.md", [.. edges]);
        var runs = new List<TimeSpan>();
        for (var i = 0; i < 7; i++)
        {
            var clock = Stopwatch.StartNew();
            await h.Graph.WalkAsync(Walk(h, "n0", 3, 1000), None);
            runs.Add(clock.Elapsed);
        }

        var median = runs.Order().ElementAt(3);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"median {median.TotalMilliseconds:F0} ms of {string.Join(", ", runs.Select(r => r.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture)))}");
        Assert.True(median < TimeSpan.FromMilliseconds(400), $"median {median.TotalMilliseconds} ms");
    }

    [Fact]
    public async Task Walk_AdmitFilter_NotWalkedThrough()
    {
        await using var h = await GraphTestHost.CreateAsync();
        // s -> r -> t: t is reached only through r; s -> u -> v
        await EdgesAsync(h, "/admit.md", new EdgeDraft(N("s"), EdgeKinds.Cites, N("r")),
            new EdgeDraft(N("r"), EdgeKinds.Cites, N("t")),
            new EdgeDraft(N("s"), EdgeKinds.Cites, N("u")), new EdgeDraft(N("u"), EdgeKinds.Cites, N("v")));
        Assert.Equal(["r", "u", "t", "v"], Keys(await h.Graph.WalkAsync(Walk(h, "s", 2), None)));
        var walk = await h.Graph.WalkAsync(Walk(h, "s", 3, admit: Refuse("r")), None);
        Assert.Equal(["u", "v"], Keys(walk));
        Assert.False(walk.NodesCapped);
    }

    [Fact]
    public async Task Walk_RefusedStart_NotFound()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await EdgesAsync(h, "/start.md", new EdgeDraft(N("s"), EdgeKinds.Cites, N("t")));
        var refused =
            await Assert.ThrowsAsync<NotFoundException>(() =>
                h.Graph.WalkAsync(Walk(h, "s", 1, admit: Refuse("s")), None));
        var missing = await Assert.ThrowsAsync<NotFoundException>(() => h.Graph.WalkAsync(Walk(h, "zz", 1), None));
        Assert.Equal(missing.Message.Replace("zz", "s", StringComparison.Ordinal), refused.Message);
    }

    [Fact]
    public async Task Walk_Admit_BeforeTheLimit_RefusedTakeNoSlot()
    {
        await using var h = await GraphTestHost.CreateAsync();
        // 15 neighbours; the 5 refused are created first: the smallest ids, the first a cut after the limit would keep
        await EdgesAsync(h, "/level.md",
            [.. Enumerable.Range(0, 15).Select(i => new EdgeDraft(N("s"), EdgeKinds.Cites, N($"n{i:D2}")))]);
        string[] refused = ["n00", "n01", "n02", "n03", "n04"];
        var walk = await h.Graph.WalkAsync(Walk(h, "s", 1, 10, Refuse(refused)), None);
        Assert.Equal(10, walk.Nodes.Count);
        Assert.DoesNotContain(walk.Nodes, n => refused.Contains(n.Node.Ref.Key));
        Assert.False(walk.NodesCapped);
        await EdgesAsync(h, "/more.md", new EdgeDraft(N("s"), EdgeKinds.Cites, N("n15")));
        var more = await h.Graph.WalkAsync(Walk(h, "s", 1, 10, Refuse(refused)), None);
        Assert.Equal(10, more.Nodes.Count);
        Assert.DoesNotContain(more.Nodes, n => refused.Contains(n.Node.Ref.Key));
        Assert.True(more.NodesCapped);
    }

    // a level is admitted nearest first in chunks of 200 until the limit is filled, plus one chunk that tells capped
    [Fact]
    public async Task Walk_Admit_AsksNearestFirstInChunks_UntilTheLimit()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await EdgesAsync(h, "/citers.md",
            [.. Enumerable.Range(0, 1400).Select(i => new EdgeDraft(N($"c{i:D4}"), EdgeKinds.Cites, N("file")))]);
        var at = h.Db.Time.GetUtcNow();
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        var unfiltered = await h.Graph.WalkAsync(Walk(h, "file", 1, 1000), None);
        foreach (var asOf in new[] { false, true })
        {
            var counting = new CountingAdmit();
            var q = Walk(h, "file", 1, 1000, counting.Admit);
            var walk = asOf ? await h.Graph.WalkAsOfAsync(q, at, None) : await h.Graph.WalkAsync(q, None);
            Assert.Equal(unfiltered.Nodes.Select(n => n.Node.Id), walk.Nodes.Select(n => n.Node.Id));
            Assert.True(walk.NodesCapped);
            // the start, then five chunks that fill the limit and one that finds the 1,001st
            Assert.Equal([1, 200, 200, 200, 200, 200, 200], counting.Calls);
        }
    }

    // refused nodes must not set the cap flag: the level is asked until one more admitted node turns up or it ends
    [Fact]
    public async Task Walk_Admit_LimitFilled_RefusedRestSetsNoCap()
    {
        await using var h = await GraphTestHost.CreateAsync();
        // 600 neighbours: the 200 first admitted, the 400 after refused
        await EdgesAsync(h, "/level.md",
            [.. Enumerable.Range(0, 600).Select(i => new EdgeDraft(N("s"), EdgeKinds.Cites, N($"n{i:D3}")))]);
        var counting = new CountingAdmit([.. Enumerable.Range(200, 400).Select(i => $"n{i:D3}")]);
        var walk = await h.Graph.WalkAsync(Walk(h, "s", 2, 200, counting.Admit), None);
        Assert.Equal(Enumerable.Range(0, 200).Select(i => $"n{i:D3}"), Keys(walk));
        Assert.False(walk.NodesCapped);
        Assert.Equal([1, 200, 200, 200], counting.Calls);
    }

    // a path search side must not be admitted whole and cut to its 2,000 nodes after
    [Fact]
    public async Task Path_Admit_AsksInChunks_UntilTheSideIsFull()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await EdgesAsync(h, "/side.md",
            [.. Enumerable.Range(0, 2200).Select(i => new EdgeDraft(N("hub"), EdgeKinds.Cites, N($"n{i:D4}")))]);
        await EdgesAsync(h, "/far.md", new EdgeDraft(N("far"), EdgeKinds.Cites, N("end")));
        var counting = new CountingAdmit();
        var set = await h.Graph.PathsAsync(N("hub"), N("far"), [h.Personal], None, admit: counting.Admit);
        Assert.Empty(set.Paths);
        // the two ends, the far side's one neighbour, then ten chunks fill the hub's side
        Assert.Equal([1, 1, .. Enumerable.Repeat(200, 10), 1], counting.Calls);
    }

    /// <summary>
    ///     Personal a -cites-> b, a -cites-> w -cites-> x and c -cites-> d; a work file links a to c (a work edge between two
    ///     personal
    ///     nodes); w is then a work node behind its personal edge.
    /// </summary>
    private static async Task<GraphTestHost> TwoOrganisationsAsync()
    {
        var h = await GraphTestHost.CreateAsync();
        await EdgesAsync(h, "/home.md", new EdgeDraft(N("a"), EdgeKinds.Cites, N("b")),
            new EdgeDraft(N("a"), EdgeKinds.Cites, N("w")), new EdgeDraft(N("w"), EdgeKinds.Cites, N("x")),
            new EdgeDraft(N("c"), EdgeKinds.Cites, N("d")));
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
    public async Task Walk_OtherOrg_NotWalkedNorReturned()
    {
        await using var h = await TwoOrganisationsAsync();
        Assert.Equal(["b"], Keys(await h.Graph.WalkAsync(Walk(h, "a", 3), None)));
        var both = await h.Graph.WalkAsync(new WalkQuery(N("a"), 3, null, [h.Personal, h.Work], 50), None);
        Assert.Equal(["b", "w", "c", "x", "d"], Keys(both));
        var hidden = await Assert.ThrowsAsync<NotFoundException>(() => h.Graph.WalkAsync(Walk(h, "w", 1), None));
        var none = await Assert.ThrowsAsync<NotFoundException>(() => h.Graph.WalkAsync(Walk(h, "zz", 1), None));
        Assert.Equal(none.Message.Replace("zz", "w", StringComparison.Ordinal), hidden.Message);
        Assert.Empty((await h.Graph.WalkAsync(new WalkQuery(N("w"), 3, null, [h.Work], 50), None)).Nodes);
        // the limit counts nodes of the scope only: one slot is enough for b
        var one = await h.Graph.WalkAsync(Walk(h, "a", 3, 1), None);
        Assert.Equal(["b"], Keys(one));
        Assert.False(one.NodesCapped);
    }

    [Fact]
    public async Task Walk_RemovedEdge_NotWalked()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await EdgesAsync(h, "/r.md", new EdgeDraft(N("a"), EdgeKinds.Cites, N("b")),
            new EdgeDraft(N("b"), EdgeKinds.Cites, N("c")), new EdgeDraft(N("e"), EdgeKinds.Holds, N("a")));
        await EdgesAsync(h, "/r.md", new EdgeDraft(N("b"), EdgeKinds.Cites, N("c")),
            new EdgeDraft(N("e"), EdgeKinds.Holds, N("a")));
        Assert.Equal(["e"], Keys(await h.Graph.WalkAsync(Walk(h, "a", 3), None)));
    }

    [Fact]
    public async Task Walk_Refuses_Depth0_Depth5_Limit1001_EmptyRules()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await EdgesAsync(h, "/x.md", new EdgeDraft(N("a"), EdgeKinds.Cites, N("b")));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.WalkAsync(Walk(h, "a", 0), None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.WalkAsync(Walk(h, "a", 5), None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.WalkAsync(Walk(h, "a", 1, 1001), None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.WalkAsync(Walk(h, "a", 1, 0), None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.WalkAsync(Walk(h, "a", 1, rules: []), None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.WalkAsync(Walk(h, "a", 1, rules: [new WalkRule("no-such", WalkDirection.Both)]), None));
        Assert.Equal(["b"], Keys(await h.Graph.WalkAsync(Walk(h, "a", 4, 1000), None)));
    }

    [Fact]
    public async Task EdgesAmong_FirstIdsFirst_TotalCounted()
    {
        await using var h = await GraphTestHost.CreateAsync();
        // 15 edges among the children first (smaller ids), then the 10 steps from s (larger ids); one edge leaves the set
        var among = Enumerable.Range(0, 15)
            .Select(i => new EdgeDraft(N($"c{i % 10}"), EdgeKinds.LinksTo, N($"c{(i + 1 + i / 10) % 10}"))).ToArray();
        await EdgesAsync(h, "/among.md", among);
        await EdgesAsync(h, "/star.md",
            [.. Enumerable.Range(0, 10).Select(i => new EdgeDraft(N("s"), EdgeKinds.Cites, N($"c{i}")))]);
        await EdgesAsync(h, "/out.md", new EdgeDraft(N("c0"), EdgeKinds.Cites, N("outside")));
        var walk = await h.Graph.WalkAsync(Walk(h, "s", 1, 10), None);
        Assert.Equal(10, walk.Nodes.Count);
        var set = walk.Nodes.Select(n => n.Node.Id).Append(walk.Start.Id).ToList();
        var steps = walk.Nodes.Select(n => n.ViaEdgeId).ToList();

        var page = await h.Graph.EdgesAmongAsync(set, null, [h.Personal], steps, 10, None);
        Assert.Equal(among.Length + 10, page.Total);
        Assert.Equal(steps.Order(), page.Edges.Select(e => e.Id));
        Assert.All(page.Edges, e => Assert.Equal(("s", EdgeKinds.Cites), (e.From.Key, e.Kind)));
        var more = await h.Graph.EdgesAmongAsync(set, null, [h.Personal], steps, 15, None);
        Assert.Equal(steps.Order(), more.Edges.Take(10).Select(e => e.Id));
        var rest = more.Edges.Skip(10).Select(e => e.Id).ToList();
        Assert.Equal(5, rest.Count);
        Assert.Equal(rest.Order(), rest);
        Assert.True(rest.Max() < steps.Min()); // the other edges by id, the smallest first
        var all = await h.Graph.EdgesAmongAsync(set, null, [h.Personal], steps, 4000, None);
        Assert.Equal(among.Length + 10, all.Edges.Count);
        Assert.DoesNotContain(all.Edges, e => e.To.Key == "outside");
        var linksTo = await h.Graph.EdgesAmongAsync(set, [EdgeKinds.LinksTo], [h.Personal], [], 4000, None);
        Assert.Equal((among.Length, among.Length), (linksTo.Total, linksTo.Edges.Count));
    }

    [Fact]
    public async Task EdgesAmong_OtherOrgEdge_NotCounted()
    {
        await using var h = await TwoOrganisationsAsync();
        var a = (await h.Graph.NodeAsync(N("a"), None))!;
        var c = (await h.Graph.NodeAsync(N("c"), None))!;
        var d = (await h.Graph.NodeAsync(N("d"), None))!;
        var personal = await h.Graph.EdgesAmongAsync([a.Id, c.Id, d.Id], null, [h.Personal], [], 10, None);
        Assert.Equal(1, personal.Total); // c -cites-> d; the work edge a -links-to-> c is not counted
        Assert.Equal([("c", "d")], personal.Edges.Select(e => (e.From.Key, e.To.Key)));
        var both = await h.Graph.EdgesAmongAsync([a.Id, c.Id, d.Id], null, [h.Personal, h.Work], [], 10, None);
        Assert.Equal(2, both.Total);
        Assert.Contains(both.Edges, e => e.Kind == EdgeKinds.LinksTo && e.OrgId == h.Work);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.EdgesAmongAsync([a.Id], null, [h.Personal], [], 4001, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.EdgesAmongAsync([a.Id], null, [h.Personal], [], 0, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.EdgesAmongAsync([.. Enumerable.Range(1, 1002).Select(i => (long)i)], null, [h.Personal], [], 10,
                None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.EdgesAmongAsync([a.Id], [], [h.Personal], [], 10, None));
    }

    [Fact]
    public async Task EdgesAmong_IdsOutsideTheScope_Ignored()
    {
        await using var h = await GraphTestHost.CreateAsync();
        // personal edges from a to b, w (then a work node), r (then removed) and f (refused by the filter)
        await EdgesAsync(h, "/set.md", new EdgeDraft(N("a"), EdgeKinds.Cites, N("b")),
            new EdgeDraft(N("a"), EdgeKinds.Cites, N("w")), new EdgeDraft(N("a"), EdgeKinds.Cites, N("r")),
            new EdgeDraft(N("a"), EdgeKinds.Cites, N("f")));
        var ids = new List<long>();
        foreach (var key in new[] { "a", "b", "w", "r", "f" })
            ids.Add((await h.Graph.NodeAsync(N(key), None))!.Id);
        await h.Db.Writer.WriteAsync(ChangeContext.Hub, async (s, ct) =>
        {
            var db = s.Db<GraphDbContext>();
            db.Nodes.Single(n => n.Key == "w").OrgId = h.Work;
            db.Nodes.Single(n => n.Key == "r").IsRemoved = true;
            return await db.SaveChangesAsync(ct);
        }, None);
        var all = await h.Graph.EdgesAmongAsync(ids, null, [h.Personal], [], 10, None);
        ids.Add(1_000_000); // an id no node has
        var refusedIds = await h.Graph.EdgesAmongAsync(ids, null, [h.Personal], [], 10, None, Refuse("f"));
        Assert.Equal(["b", "f"], all.Edges.Select(e => e.To.Key)); // w is of another organisation
        Assert.Equal(2, all.Total);
        Assert.Equal(["b"], refusedIds.Edges.Select(e => e.To.Key));
        Assert.Equal(1, refusedIds.Total);
    }

    [Fact]
    public async Task Admit_AskedInChunksOf500()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await EdgesAsync(h, "/wide.md",
            [.. Enumerable.Range(0, 1200).Select(i => new EdgeDraft(N("hub"), EdgeKinds.Cites, N($"n{i:D4}")))]);
        var asked = new List<int>();
        AdmitNodes admit = (nodes, _) =>
        {
            lock (asked)
            {
                asked.Add(nodes.Count);
            }

            return Task.FromResult<IReadOnlySet<long>>(nodes.Where(n => n.Ref.Key != "n0000").Select(n => n.Id)
                .ToHashSet());
        };
        var walk = await h.Graph.WalkAsync(Walk(h, "hub", 1, 1000, admit), None);
        // the start, then the walk's level in chunks of 200 until one more than the limit is admitted (n0000 refused)
        Assert.Equal([1, 200, 200, 200, 200, 200, 200], asked);
        Assert.Equal((1000, true), (walk.Nodes.Count, walk.NodesCapped));
        Assert.DoesNotContain(walk.Nodes, n => n.Node.Ref.Key == "n0000");
        asked.Clear();
        var edges = await h.Graph.NodeEdgesAsync(N("hub"), [h.Personal], null, 10, None, admit);
        Assert.Equal([1, 500, 500, 200], asked);
        Assert.Equal(1199, edges.Total);
    }

    [Fact]
    public async Task Find_PageCap_Stops_HasMoreOnlyAfterAnAdmittedMatch()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal,
            [.. Enumerable.Range(0, 60).Select(i => new NodeDraft(N($"k{i:D2}/T"), $"k{i:D2}/T"))], ChangeContext.Hub,
            None);
        var asked = 0;

        AdmitNodes FirstRefused(int refused)
        {
            return (nodes, _) =>
            {
                asked++;
                return Task.FromResult<IReadOnlySet<long>>(nodes
                    .Where(n => string.CompareOrdinal(n.Ref.Key, $"k{refused:D2}") >= 0).Select(n => n.Id).ToHashSet());
            };
        }

        // ten pages of refused matches: the read stops and does not say "more", as refused rows never set the flag
        var capped = await h.Graph.FindNodesPageAsync("T", 5, [h.Personal], FirstRefused(55), None);
        Assert.Equal((0, false, 10), (capped.Matches.Count, capped.HasMore, asked));
        asked = 0;
        var nine = await h.Graph.FindNodesPageAsync("T", 5, [h.Personal], FirstRefused(45), None);
        Assert.Equal(["k45/T", "k46/T", "k47/T", "k48/T", "k49/T"], nine.Matches.Select(m => m.Node.Ref.Key));
        Assert.Equal((true, 10), (nine.HasMore, asked));
        // read to the end of both groups: nothing more
        var all = await h.Graph.FindNodesPageAsync("T", 200, [h.Personal], FirstRefused(10), None);
        Assert.Equal((50, false), (all.Matches.Count, all.HasMore));
        // the limit reached with admitted matches left out of the page
        var cut = await h.Graph.FindNodesPageAsync("T", 20, [h.Personal], FirstRefused(10), None);
        Assert.Equal((20, true), (cut.Matches.Count, cut.HasMore));
        Assert.Equal(cut.Matches, await h.Graph.FindNodesAsync("T", 20, [h.Personal], None, admit: FirstRefused(10)));
    }

    // the label group's page cap must not be flagged by the key group's hit; rows the filter names are left out before the limit
    [Fact]
    public async Task Find_EachGroupFlagsByItsOwnHits_KeyFilterLeavesNodesOutBeforeTheLimit()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var hiddenFiles = Enumerable.Range(0, 60).Select(i => $"C:/m/Hidden-{i:D2}.md").ToList();
        await h.Graph.UpsertNodesAsync(h.Personal, [
            .. Enumerable.Range(0, 60).Select(i => new NodeDraft(new NodeRef(NodeKinds.Card, $"C:/m/c{i:D2}.md"), "T")),
            .. hiddenFiles.Select(k => new NodeDraft(new NodeRef(NodeKinds.File, k), "T")),
            new NodeDraft(N("x/T"), "x/T"), new NodeDraft(N("z"), "T"),
            new NodeDraft(new NodeRef(NodeKinds.Task, "Z-1"), "T")
        ], ChangeContext.Hub, None);
        AdmitNodes cardsRefused = (nodes, _) =>
            Task.FromResult<IReadOnlySet<long>>(nodes.Where(n => n.Ref.Kind != NodeKinds.Card).Select(n => n.Id)
                .ToHashSet());
        AdmitNodes scope = (nodes, _) => Task.FromResult<IReadOnlySet<long>>(nodes.Where(n =>
            (n.Ref.Kind != NodeKinds.Card || n.Ref.Key == "C:/m/c07.md")
            && !hiddenFiles.Contains(n.Ref.Key)).Select(n => n.Id).ToHashSet());

        static string Keys(NodeMatchPage page)
        {
            return string.Join(' ', page.Matches.Select(m => m.Node.Ref.Key));
        }

        // the key group's hit x/T; the label group's 10 pages hold refused card nodes only: no hit of its own, no flag
        var own = await h.Graph.FindNodesPageAsync("T", 5, [h.Personal], cardsRefused, None);
        Assert.Equal(("x/T", false), (Keys(own), own.HasMore));
        // without the filter z sits behind 10 pages of card nodes; with the card keys only, Z-1 behind 10 pages of files at hidden keys;
        // with both (each key in another case) they are left out in the query and both are found
        var unfiltered = await h.Graph.FindNodesPageAsync("T", 5, [h.Personal], scope, None);
        Assert.DoesNotContain("z", unfiltered.Matches.Select(m => m.Node.Ref.Key));
        var cardsOnly = await h.Graph.FindNodesPageAsync("T", 5, [h.Personal], scope, None,
            keys: new NodeKeyFilter(["c:/M/C07.md"], []));
        Assert.Equal(("x/T C:/m/c07.md z", true), (Keys(cardsOnly), cardsOnly.HasMore));
        var filtered = await h.Graph.FindNodesPageAsync("T", 5, [h.Personal], scope, None,
            keys: new NodeKeyFilter(["c:/M/C07.md"], [.. hiddenFiles.Select(k => k.ToUpperInvariant())]));
        Assert.Equal(("x/T C:/m/c07.md z Z-1", false), (Keys(filtered), filtered.HasMore));
    }

    // a hidden key outside ASCII must not become an any-case pattern that matches every key of its length
    [Fact]
    public async Task Find_KeyFilter_HiddenKeyOutsideAscii_LeavesNoOtherKeyOut()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal, [
            new NodeDraft(new NodeRef(NodeKinds.File, "C:/m/note.md"), "T"),
            new NodeDraft(new NodeRef(NodeKinds.File, "C:/m/План.md"), "T")
        ], ChangeContext.Hub, None);
        AdmitNodes scope = (nodes, _) =>
            Task.FromResult<IReadOnlySet<long>>(nodes.Where(n => n.Ref.Key != "C:/m/План.md").Select(n => n.Id)
                .ToHashSet());

        var found = await h.Graph.FindNodesPageAsync("T", 5, [h.Personal], scope, None,
            keys: new NodeKeyFilter([], ["c:/M/плАН.md"]));

        Assert.Equal(("C:/m/note.md", false),
            (string.Join(' ', found.Matches.Select(m => m.Node.Ref.Key)), found.HasMore));
    }

    [Fact]
    public async Task NodeEdges_KeysetPages_NoDuplicates_TotalAndByKindOverAll()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var outgoing = Enumerable.Range(0, 15).Select(i => new EdgeDraft(N("a"), EdgeKinds.Cites, N($"b{i:D2}")))
            .ToList();
        var incoming = Enumerable.Range(0, 10).Select(i => new EdgeDraft(N($"c{i:D2}"), EdgeKinds.LinksTo, N("a")))
            .ToList();
        await EdgesAsync(h, "/edges.md", [.. outgoing, .. incoming]);
        await EdgesAsync(h, "/elsewhere.md", new EdgeDraft(N("b00"), EdgeKinds.Cites, N("c00")));
        var pages = new List<NodeEdgePage>();
        long? after = null;
        do
        {
            pages.Add(await h.Graph.NodeEdgesAsync(N("a"), [h.Personal], after, 10, None));
            after = pages[^1].Edges[^1].Edge.Id;
        } while (pages[^1].HasMore);

        Assert.Equal([10, 10, 5], pages.Select(p => p.Edges.Count));
        var edges = pages.SelectMany(p => p.Edges).ToList();
        Assert.Equal(outgoing.Count + incoming.Count, edges.Select(e => e.Edge.Id).Distinct().Count());
        Assert.Equal(edges.Select(e => e.Edge.Id).Order(), edges.Select(e => e.Edge.Id));
        Assert.All(pages, p => Assert.Equal(outgoing.Count + incoming.Count, p.Total));
        Assert.All(pages,
            p => Assert.Equal(
                new Dictionary<string, int>
                { [EdgeKinds.Cites] = outgoing.Count, [EdgeKinds.LinksTo] = incoming.Count }, p.ByKind));
        Assert.All(edges, e => Assert.Equal(e.Edge.Kind == EdgeKinds.Cites, e.Outgoing));
        Assert.All(edges, e => Assert.Equal(e.Outgoing ? e.Edge.To : e.Edge.From, e.Other.Ref));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.NodeEdgesAsync(N("a"), [h.Personal], null, 201, None));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Graph.NodeEdgesAsync(N("zz"), [h.Personal], null, 10, None));
    }

    [Fact]
    public async Task NodeEdges_Admit_PagesAndCountsAdmittedOnly()
    {
        await using var h = await GraphTestHost.CreateAsync();
        // 15 cites edges to docs, 5 holds edges to facts the scope sees, 5 to facts it does not; the refused facts come first by id
        var refusedFacts = Enumerable.Range(0, 5).Select(i => $"F-r{i}").ToArray();
        await EdgesAsync(h, "/refused.md",
            [.. refusedFacts.Select(k => new EdgeDraft(N("a"), EdgeKinds.Holds, new NodeRef(NodeKinds.Fact, k)))]);
        await EdgesAsync(h, "/docs.md",
            [.. Enumerable.Range(0, 15).Select(i => new EdgeDraft(N("a"), EdgeKinds.Cites, N($"d{i:D2}")))]);
        await EdgesAsync(h, "/facts.md",
        [
            .. Enumerable.Range(0, 5).Select(i =>
                new EdgeDraft(N("a"), EdgeKinds.Holds, new NodeRef(NodeKinds.Fact, $"F-ok{i}")))
        ]);
        // the filter also refuses a doc: only fact neighbours are asked, so the doc stays listed
        var admit = Refuse([.. refusedFacts, "d00"]);
        var first = await h.Graph.NodeEdgesAsync(N("a"), [h.Personal], null, 10, None, admit, [NodeKinds.Fact]);
        var second = await h.Graph.NodeEdgesAsync(N("a"), [h.Personal], first.Edges[^1].Edge.Id, 10, None, admit,
            [NodeKinds.Fact]);
        Assert.Equal((10, true, 10, false), (first.Edges.Count, first.HasMore, second.Edges.Count, second.HasMore));
        var listed = first.Edges.Concat(second.Edges).ToList();
        Assert.DoesNotContain(listed, e => refusedFacts.Contains(e.Other.Ref.Key));
        Assert.Contains(listed, e => e.Other.Ref.Key == "d00");
        Assert.Equal((20, 20), (first.Total, second.Total));
        Assert.Equal(new Dictionary<string, int> { [EdgeKinds.Cites] = 15, [EdgeKinds.Holds] = 5 }, first.ByKind);
        // without admitKinds every neighbour is asked: the doc goes too
        var every = await h.Graph.NodeEdgesAsync(N("a"), [h.Personal], null, 200, None, admit);
        Assert.Equal(19, every.Total);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Graph.NodeEdgesAsync(N("a"), [h.Personal], null, 10, None, Refuse("a")));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Graph.NodeEdgesAsync(new NodeRef(NodeKinds.Fact, "F-r0"), [h.Personal], null, 10, None, admit));
    }

    [Fact]
    public async Task NodeEdges_OtherEndOfAnotherOrg_NotListedNorCounted()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(N("p1"), "p1"), new NodeDraft(N("p2"), "p2")],
            ChangeContext.Hub, None);
        // a work file: W and w1..w4 are created as work nodes; p1 and p2 stay personal, their edges are work-class
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:test", "/work.md",
        [
            .. Enumerable.Range(1, 4).Select(i => new EdgeDraft(N("W"), EdgeKinds.Cites, N($"w{i}"))),
            new EdgeDraft(N("W"), EdgeKinds.Cites, N("p1")),
            new EdgeDraft(N("p2"), EdgeKinds.LinksTo, N("W"))
        ], ChangeContext.Hub, None);
        Assert.Equal(h.Personal, (await h.Graph.NodeAsync(N("p1"), None))!.OrgId);
        var first = await h.Graph.NodeEdgesAsync(N("W"), [h.Work], null, 3, None);
        var second = await h.Graph.NodeEdgesAsync(N("W"), [h.Work], first.Edges[^1].Edge.Id, 3, None);
        Assert.Equal((3, true, 1, false), (first.Edges.Count, first.HasMore, second.Edges.Count, second.HasMore));
        Assert.All(first.Edges.Concat(second.Edges),
            e => Assert.StartsWith("w", e.Other.Ref.Key, StringComparison.Ordinal));
        Assert.Equal(4, first.Total);
        Assert.Equal(new Dictionary<string, int> { [EdgeKinds.Cites] = 4 }, first.ByKind);
        var both = await h.Graph.NodeEdgesAsync(N("W"), [h.Personal, h.Work], null, 200, None);
        Assert.Equal((6, 6, false), (both.Edges.Count, both.Total, both.HasMore));
        Assert.Equal(new Dictionary<string, int> { [EdgeKinds.Cites] = 5, [EdgeKinds.LinksTo] = 1 }, both.ByKind);
        await Assert.ThrowsAsync<NotFoundException>(() => h.Graph.NodeEdgesAsync(N("p1"), [h.Work], null, 10, None));
        // p1's only edge is work-class: not in a personal-only scope
        Assert.Equal(0, (await h.Graph.NodeEdgesAsync(N("p1"), [h.Personal], null, 10, None)).Total);
    }

    [Fact]
    public async Task Find_Admit_BeforeTheLimit_CountsAdmittedOnly()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal,
            [.. Enumerable.Range(0, 60).Select(i => new NodeDraft(N($"k{i:D2}/T"), $"k{i:D2}/T"))], ChangeContext.Hub,
            None);
        // the 10 refused come first in the key order: a filter after the cut would keep them and return fewer
        var refused = Enumerable.Range(0, 10).Select(i => $"k{i:D2}/T").ToArray();
        var admit = Refuse(refused);
        var found = await h.Graph.FindNodesAsync("T", 51, [h.Personal], None, admit: admit);
        Assert.Equal(50, found.Count);
        Assert.DoesNotContain(found, m => refused.Contains(m.Node.Ref.Key));
        Assert.All(found, m => Assert.True(m.ByKey));
        await h.Graph.UpsertNodesAsync(h.Personal,
            [new NodeDraft(N("k60/T"), "k60/T"), new NodeDraft(N("k61/T"), "k61/T")], ChangeContext.Hub, None);
        var more = await h.Graph.FindNodesAsync("T", 51, [h.Personal], None, admit: admit);
        Assert.Equal(51, more.Count);
        Assert.DoesNotContain(more, m => refused.Contains(m.Node.Ref.Key));
        Assert.Equal(more.Select(m => m.Node.Ref.Key).Order(StringComparer.Ordinal), more.Select(m => m.Node.Ref.Key));
        // no filter: the plain order and cut
        var plain = await h.Graph.FindNodesAsync("T", 51, [h.Personal], None);
        Assert.Equal(Enumerable.Range(0, 51).Select(i => $"k{i:D2}/T"), plain.Select(m => m.Node.Ref.Key));
    }

    [Fact]
    public async Task Find_Admit_LabelMatchesAfterKeys_AskedToo()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal,
            [
                new NodeDraft(N("x/T"), "x/T"), new NodeDraft(N("y/T"), "y/T"), new NodeDraft(N("l1"), "T"),
                new NodeDraft(N("l2"), "T"), new NodeDraft(N("l3"), "T")
            ],
            ChangeContext.Hub, None);
        var found = await h.Graph.FindNodesAsync("T", 3, [h.Personal], None, admit: Refuse("x/T", "l1"));
        Assert.Equal(["y/T", "l2", "l3"], found.Select(m => m.Node.Ref.Key));
        Assert.Equal([true, false, false], found.Select(m => m.ByKey));
    }

    private sealed class CountingAdmit(params string[] refused)
    {
        public List<int> Calls { get; } = [];

        public AdmitNodes Admit => (nodes, _) =>
        {
            lock (Calls)
            {
                Calls.Add(nodes.Count);
            }

            return Task.FromResult<IReadOnlySet<long>>(nodes.Where(n => !refused.Contains(n.Ref.Key)).Select(n => n.Id)
                .ToHashSet());
        };
    }
}
