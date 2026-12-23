using System.Diagnostics;
using System.Text.Json;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Tests;

/// <summary>The Atlas set as it was at an instant (inclusive), organisations as they are today.</summary>
public sealed class SetAtTests
{
    private const string Origin = "parser:setat";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NodeRef T(string key)
    {
        return new NodeRef(NodeKinds.Table, key);
    }

    private static EdgeDraft Ref(string from, string to, int? line = null, string? attrs = null)
    {
        return new EdgeDraft(T(from), EdgeKinds.References, T(to), 1, line, attrs);
    }

    private static NodeAttrDraft A(string node, string json, int? line = null)
    {
        return new NodeAttrDraft(T(node), json, line);
    }

    private static Task<EdgeDiff> Write(GraphTestHost h, string slot, IReadOnlyList<EdgeDraft> edges,
        IReadOnlyList<NodeAttrDraft>? attrs = null, long? org = null)
    {
        return h.Graph.ReplaceEdgesAsync(org ?? h.Personal, Origin, "C:/setat/" + slot, edges, null, attrs ?? [],
            ChangeContext.Owner, Ct);
    }

    private static Task<ParsedSet> At(GraphTestHost h, DateTimeOffset at, IReadOnlyCollection<long>? orgs = null,
        int nodes = 2000, int edges = 6000,
        AdmitNodes? admit = null)
    {
        return h.Graph.ParsedSetAtAsync([Origin], null, orgs ?? [h.Personal], at, nodes, edges, Ct, admit);
    }

    private static Task<ParsedSet> Live(GraphTestHost h, IReadOnlyCollection<long>? orgs = null, int nodes = 2000,
        int edges = 6000, AdmitNodes? admit = null)
    {
        return h.Graph.ParsedSetAsync([Origin], null, orgs ?? [h.Personal], nodes, edges, Ct, admit);
    }

    /// <summary>Moves the clock a minute on and returns the new instant.</summary>
    private static DateTimeOffset Tick(GraphTestHost h)
    {
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        return h.Db.Time.GetUtcNow();
    }

    private static string Keys(ParsedSet s)
    {
        return string.Join(",", s.Nodes.Select(n => n.Node.Ref.Key));
    }

    private static string EdgeKeys(ParsedSet s)
    {
        return string.Join(",", s.Edges.Select(e => e.Edge.From.Key + ">" + e.Edge.To.Key));
    }

    /// <summary>Everything a set returns, as one string.</summary>
    private static string Shape(ParsedSet s)
    {
        return JsonSerializer.Serialize(new
        {
            nodes = s.Nodes.Select(n => new { n.Node, n.Attrs }),
            edges = s.Edges.Select(e => new { e.Edge, e.Line, e.Attrs }),
            s.NodesCapped,
            s.EdgesCapped,
            s.EdgesTotal,
            s.AttrsCapped
        });
    }

    [Fact]
    public async Task SetAt_Now_EqualsLive()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, "1.cs", [Ref("a", "b", 3, """{"soft":true}"""), Ref("b", "c", 7)],
            [A("a", """{"module":"Core"}""", 2), A("lonely", """{"rows":1}""")]);
        Tick(h);
        await Write(h, "2.cs", [Ref("c", "d")]);
        await Write(h, "w.cs", [Ref("w1", "w2")], [A("w1", """{"module":"Acme"}""")], h.Work);
        Tick(h);
        await Write(h, "2.cs", [Ref("c", "e", 4)]); // c > d removed, c > e added
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(T("b"), "Bee")], ChangeContext.Owner, Ct);
        var now = Tick(h);
        AdmitNodes noC = (ns, _) =>
            Task.FromResult<IReadOnlySet<long>>(ns.Where(n => n.Ref.Key != "c").Select(n => n.Id).ToHashSet());

        foreach (var orgs in new[] { [h.Personal], new[] { h.Personal, h.Work } })
        {
            Assert.Equal(Shape(await Live(h, orgs)), Shape(await At(h, now, orgs)));
            // the same cuts and the same totals
            Assert.Equal(Shape(await Live(h, orgs, 3, 1)), Shape(await At(h, now, orgs, 3, 1)));
            Assert.Equal(Shape(await Live(h, orgs, admit: noC)), Shape(await At(h, now, orgs, admit: noC)));
        }

        var live = await Live(h, [h.Personal, h.Work]);
        // a set that holds something: the comparison is no empty one
        Assert.Equal("a,b,c,e,lonely,w1,w2", string.Join(",", Keys(live).Split(",").Order(StringComparer.Ordinal)));
        Assert.Equal("Bee", Assert.Single(live.Nodes, n => n.Node.Ref.Key == "b").Node.Label);
        Assert.Equal("a>b,b>c,c>e,w1>w2", string.Join(",", EdgeKeys(live).Split(",").Order(StringComparer.Ordinal)));
    }

    [Fact]
    public async Task SetAt_BeforeCreation_Empty()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var before = h.Db.Time.GetUtcNow();
        Tick(h);
        await Write(h, "1.cs", [Ref("a", "b")], [A("c", """{"rows":1}""")]);

        var then = await At(h, before);
        var now = await At(h, h.Db.Time.GetUtcNow());

        Assert.Equal((0, 0, 0, false, false),
            (then.Nodes.Count, then.Edges.Count, then.EdgesTotal, then.NodesCapped, then.EdgesCapped));
        Assert.Equal("a,b,c", Keys(now));
    }

    /// <summary>A change written at t is visible at t and not a millisecond before.</summary>
    [Fact]
    public async Task SetAt_ChangeAtTheInstant_VisibleAtThatInstant()
    {
        await using var h = await GraphTestHost.CreateAsync();
        Tick(h);
        var t = h.Db.Time.GetUtcNow();
        await Write(h, "1.cs", [Ref("a", "b")], [A("a", """{"rows":1}""")]);
        var t2 = Tick(h);
        await Write(h, "1.cs", [], [A("a", """{"rows":2}""")]);

        Assert.Equal("a>b", EdgeKeys(await At(h, t)));
        Assert.Equal("""{"rows":1}""",
            Assert.Single((await At(h, t)).Nodes, n => n.Node.Ref.Key == "a").Attrs.Single().Json);
        Assert.Empty((await At(h, t.AddMilliseconds(-1))).Nodes);
        Assert.Equal("", EdgeKeys(await At(h, t2)));
        Assert.Equal("""{"rows":2}""", Assert.Single((await At(h, t2)).Nodes).Attrs.Single().Json);
        Assert.Equal("a>b", EdgeKeys(await At(h, t2.AddMilliseconds(-1))));
        Assert.Equal("""{"rows":1}""",
            Assert.Single((await At(h, t2.AddMilliseconds(-1))).Nodes, n => n.Node.Ref.Key == "a").Attrs.Single().Json);
    }

    [Fact]
    public async Task SetAt_EdgeAddedLater_Absent()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, "1.cs", [Ref("a", "b")]);
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        await Write(h, "2.cs", [Ref("a", "c")]);

        var then = await At(h, t0);

        Assert.Equal(("a>b", "a,b", 1), (EdgeKeys(then), Keys(then), then.EdgesTotal));
        Assert.Equal("a>b,a>c", EdgeKeys(await At(h, h.Db.Time.GetUtcNow())));
    }

    [Fact]
    public async Task SetAt_RemovedSince_Present()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, "1.cs", [Ref("a", "b"), Ref("b", "c")]);
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        await Write(h, "1.cs", [Ref("b", "c")]);

        var then = await At(h, t0);

        Assert.Equal(("a>b,b>c", "a,b,c"), (EdgeKeys(then), Keys(then)));
        Assert.Equal("b>c", EdgeKeys(await Live(h)));
    }

    [Fact]
    public async Task SetAt_RemovedThenReAdded_PresentAtT()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, "1.cs", [Ref("a", "b", 1), Ref("x", "y")]);
        var t0 = h.Db.Time.GetUtcNow();
        var first = Assert.Single((await At(h, t0)).Edges, e => e.Edge.From.Key == "a").Edge.Id;
        var t1 = Tick(h);
        await Write(h, "1.cs", [Ref("x", "y")]);
        var t2 = Tick(h);
        await Write(h, "1.cs", [Ref("a", "b", 2), Ref("x", "y")]);

        var at0 = await At(h, t0);
        var at1 = await At(h, t1);
        var at2 = await At(h, t2);

        Assert.Equal((first, 1),
            (at0.Edges.Single(e => e.Edge.From.Key == "a").Edge.Id,
                at0.Edges.Single(e => e.Edge.From.Key == "a").Line));
        Assert.Equal("x>y", EdgeKeys(at1));
        Assert.Equal("x,y", Keys(at1));
        // one edge a > b at t2, the row that is live then (a re-added edge may be a new row): never both
        var again = Assert.Single(at2.Edges, e => e.Edge.From.Key == "a");
        Assert.Equal((2, 2), (again.Line, at2.EdgesTotal));
    }

    [Fact]
    public async Task SetAt_AttrChanged_OldValue()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, "1.cs", [Ref("a", "b")], [A("a", """{"rows":10}""", 5)]);
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        await Write(h, "1.cs", [Ref("a", "b")], [A("a", """{"rows":11}""", 6)]);

        var then = Assert.Single((await At(h, t0)).Nodes, n => n.Node.Ref.Key == "a").Attrs;
        var now = Assert.Single((await At(h, h.Db.Time.GetUtcNow())).Nodes, n => n.Node.Ref.Key == "a").Attrs;

        Assert.Equal([new GraphNodeAttrView(Origin, "C:/setat/1.cs", 5, """{"rows":10}""")], then);
        Assert.Equal([new GraphNodeAttrView(Origin, "C:/setat/1.cs", 6, """{"rows":11}""")], now);
    }

    [Fact]
    public async Task SetAt_EdgeAttrChanged_OldValue()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, "1.cs", [Ref("a", "b", 3, """{"refs":[{"column":"BId","soft":false}]}""")]);
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        await Write(h, "1.cs", [Ref("a", "b", 9, """{"refs":[{"column":"BId","soft":true}]}""")]);

        var then = Assert.Single((await At(h, t0)).Edges);
        var now = Assert.Single((await At(h, h.Db.Time.GetUtcNow())).Edges);

        Assert.Equal((3, """{"refs":[{"column":"BId","soft":false}]}"""), (then.Line, then.Attrs));
        Assert.Equal((9, """{"refs":[{"column":"BId","soft":true}]}"""), (now.Line, now.Attrs));
        Assert.Equal(then.Edge.Id, now.Edge.Id); // updated in place
    }

    [Fact]
    public async Task SetAt_DroppedByCatchUp_PresentBefore()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, "kept.cs", [Ref("a", "b")]);
        await Write(h, "gone.cs", [Ref("c", "d")], [A("e", """{"rows":1}""")]);
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        // a push's catch-up of a slot it does not hold: no edges, no attributes
        await h.Graph.ReplaceEdgesAsync(h.Personal, Origin, "C:/setat/gone.cs", [], null, [], ChangeContext.Owner, Ct);

        var then = await At(h, t0);
        var now = await At(h, h.Db.Time.GetUtcNow());

        Assert.Equal(("a,b,c,d,e", "a>b,c>d"), (Keys(then), EdgeKeys(then)));
        Assert.Equal(("a,b", "a>b"), (Keys(now), EdgeKeys(now)));
    }

    [Fact]
    public async Task SetAt_LabelAsItWas()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(T("b"), "Old name")], ChangeContext.Owner, Ct);
        await Write(h, "1.cs", [Ref("a", "b")]);
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(T("b"), "New name")], ChangeContext.Owner, Ct);

        Assert.Equal("Old name", Assert.Single((await At(h, t0)).Nodes, n => n.Node.Ref.Key == "b").Node.Label);
        Assert.Equal("New name",
            Assert.Single((await At(h, h.Db.Time.GetUtcNow())).Nodes, n => n.Node.Ref.Key == "b").Node.Label);
        Assert.Equal("New name", Assert.Single((await Live(h)).Nodes, n => n.Node.Ref.Key == "b").Node.Label);
    }

    /// <summary>A node raised to work after T is not in a personal view of T, nor its edges or attributes.</summary>
    [Fact]
    public async Task SetAt_OrgIsTodays_WorkNowNotInPersonal()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, "1.cs", [Ref("a", "b"), Ref("c", "b")], [A("a", """{"rows":1}"""), A("b", """{"rows":2}""")]);
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        await Write(h, "1.cs", [Ref("a", "b")],
            [A("a", """{"rows":1}"""), A("b", """{"rows":2}""")]); // c > b removed while personal
        Tick(h);
        await h.Graph.UpsertNodesAsync(h.Work, [new NodeDraft(T("b"), "b")], ChangeContext.Owner,
            Ct); // b raised to work since
        Assert.Equal(h.Work, (await h.Graph.NodeAsync(T("b"), Ct))!.OrgId);

        var personal = await At(h, t0);
        var both = await At(h, t0, [h.Personal, h.Work]);

        Assert.Equal(("a", 0, 0), (Keys(personal), personal.Edges.Count, personal.EdgesTotal));
        Assert.Equal(("a,b,c", "a>b,c>b"), (Keys(both), EdgeKeys(both)));
    }

    [Fact]
    public async Task SetAt_Caps_AndAdmit_AsTheLiveSet()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, "1.cs", [Ref("a", "b"), Ref("b", "c"), Ref("c", "d"), Ref("d", "e")]);
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        await Write(h, "1.cs", []);
        AdmitNodes noB = (ns, _) =>
            Task.FromResult<IReadOnlySet<long>>(ns.Where(n => n.Ref.Key != "b").Select(n => n.Id).ToHashSet());

        var capped = await At(h, t0, nodes: 3, edges: 1);
        var refused = await At(h, t0, admit: noB);

        Assert.Equal(("a,b,c", "a>b", true, true, 4),
            (Keys(capped), EdgeKeys(capped), capped.NodesCapped, capped.EdgesCapped, capped.EdgesTotal));
        Assert.Equal(("a,c,d,e", "c>d,d>e", 2), (Keys(refused), EdgeKeys(refused), refused.EdgesTotal));
        await Assert.ThrowsAsync<RefusedException>(() => At(h, t0, nodes: 2001));
    }

    /// <summary>A wall-clock budget over about 30,000 change-log rows: median at most 1 s. Run alone (explicit).</summary>
    [Fact(Explicit = true)]
    public async Task SetAt_Timing_6000Edges()
    {
        await using var h = await GraphTestHost.CreateAsync();
        const int Slots = 30, PerSlot = 200;

        EdgeDraft E(int slot, int i, int line)
        {
            return new EdgeDraft(T($"t{slot}_{i}"), EdgeKinds.References, T($"t{slot}_{(i + 1) % PerSlot}"), 1, line);
        }

        List<EdgeDraft> SlotEdges(int slot, int lineShift, Func<int, bool>? keep = null)
        {
            return
            [
                .. Enumerable.Range(0, PerSlot).Where(i => keep?.Invoke(i) ?? true)
                    .Select(i => E(slot, i, i + 1 + lineShift))
            ];
        }

        for (var s = 0; s < Slots; s++)
            await Write(h, $"{s}.cs", SlotEdges(s, 0));
        var middle = Tick(h);
        // every line moved 3 times; 5 % removed and re-added (a new row each)
        for (var round = 1; round <= 3; round++)
        {
            for (var s = 0; s < Slots; s++)
                await Write(h, $"{s}.cs", SlotEdges(s, round * 10));
            Tick(h);
        }

        for (var s = 0; s < Slots; s++)
            await Write(h, $"{s}.cs", SlotEdges(s, 30, i => i % 20 != 0));
        Tick(h);
        for (var s = 0; s < Slots; s++)
            await Write(h, $"{s}.cs", SlotEdges(s, 30));
        var at = Tick(h);
        Assert.Equal(6000, (await At(h, at)).Edges.Count);
        for (var i = 0; i < 5; i++)
            await At(h, middle);
        var runs = new List<TimeSpan>();
        for (var i = 0; i < 31; i++)
        {
            var clock = Stopwatch.StartNew();
            await At(h, middle);
            runs.Add(clock.Elapsed);
        }

        var median = runs.Order().ElementAt(15);
        TestContext.Current.TestOutputHelper?.WriteLine($"median {median.TotalMilliseconds:F0} ms");
        Assert.True(median <= TimeSpan.FromSeconds(1), $"median {median.TotalMilliseconds} ms");
    }
}
