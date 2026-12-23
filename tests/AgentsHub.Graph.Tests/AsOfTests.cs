using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>The graph as of a past instant: rows as they were then, organisations and visibility as they are now.</summary>
public sealed class AsOfTests
{
    private const string Origin = "parser:asof";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NodeRef D(string key)
    {
        return new NodeRef(NodeKinds.Doc, key);
    }

    private static Task Edges(GraphTestHost h, long org, string slot,
        params (NodeRef From, string Kind, NodeRef To)[] edges)
    {
        return h.Graph.ReplaceEdgesAsync(org, Origin, "C:/asof/" + slot,
            [.. edges.Select(e => new EdgeDraft(e.From, e.Kind, e.To))], ChangeContext.Owner, Ct);
    }

    /// <summary>Moves the clock a minute on and returns the new instant.</summary>
    private static DateTimeOffset Tick(GraphTestHost h)
    {
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        return h.Db.Time.GetUtcNow();
    }

    private static WalkQuery Q(NodeRef start, IReadOnlyCollection<long> orgs, int depth = 1, AdmitNodes? admit = null)
    {
        return new WalkQuery(start, depth, null, orgs, 1000, admit);
    }

    private static List<string> Keys(WalkSet w)
    {
        return [.. w.Nodes.Select(n => n.Node.Ref.Key)];
    }

    [Fact]
    public async Task WalkAsOf_EdgeAddedLater_Absent()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Edges(h, h.Personal, "1.md", (D("a"), EdgeKinds.Names, D("b")));
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        await Edges(h, h.Personal, "2.md", (D("a"), EdgeKinds.Names, D("c")));

        var then = await h.Graph.WalkAsOfAsync(Q(D("a"), [h.Personal]), t0, Ct);
        var ids = new[] { then.Start.Id }.Concat(then.Nodes.Select(n => n.Node.Id)).ToList();
        var c = (await h.Graph.NodeAsync(D("c"), Ct))!;
        var among = await h.Graph.EdgesAmongAsOfAsync([.. ids, c.Id], null, [h.Personal], [], 10, t0, Ct);
        var now = await h.Graph.WalkAsync(Q(D("a"), [h.Personal]), Ct);

        Assert.Equal(["b"], Keys(then));
        Assert.Equal((1, "b"), (among.Total, Assert.Single(among.Edges).To.Key));
        Assert.Equal(["b", "c"], Keys(now)); // positive control
        // the node created later is no start then
        await Assert.ThrowsAsync<NotFoundException>(() => h.Graph.WalkAsOfAsync(Q(D("c"), [h.Personal]), t0, Ct));
    }

    [Fact]
    public async Task WalkAsOf_RemovedSince_Present()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Edges(h, h.Personal, "1.md", (D("a"), EdgeKinds.Names, D("b")), (D("b"), EdgeKinds.Names, D("c")));
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        await Edges(h, h.Personal, "1.md", (D("b"), EdgeKinds.Names, D("c")));
        var t1 = h.Db.Time.GetUtcNow();

        var then = await h.Graph.WalkAsOfAsync(Q(D("a"), [h.Personal], 2), t0, Ct);
        var after = await h.Graph.WalkAsOfAsync(Q(D("a"), [h.Personal], 2), t1, Ct);
        var ids = new[] { then.Start.Id }.Concat(then.Nodes.Select(n => n.Node.Id)).ToList();

        Assert.Equal([("b", 1), ("c", 2)], then.Nodes.Select(n => (n.Node.Ref.Key, n.Hops)));
        Assert.Equal(2, (await h.Graph.EdgesAmongAsOfAsync(ids, null, [h.Personal], [], 10, t0, Ct)).Total);
        Assert.Empty(after.Nodes);
        Assert.Equal(1, (await h.Graph.EdgesAmongAsOfAsync(ids, null, [h.Personal], [], 10, t1, Ct)).Total);
    }

    [Fact]
    public async Task WalkAsOf_NodeLabelAsThen()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(D("b"), "Old name")], ChangeContext.Owner, Ct);
        await Edges(h, h.Personal, "1.md", (D("a"), EdgeKinds.Names, D("b")));
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(D("b"), "New name")], ChangeContext.Owner, Ct);

        var then = await h.Graph.WalkAsOfAsync(Q(D("a"), [h.Personal]), t0, Ct);
        var now = await h.Graph.WalkAsOfAsync(Q(D("a"), [h.Personal]), h.Db.Time.GetUtcNow(), Ct);

        Assert.Equal("Old name", Assert.Single(then.Nodes).Node.Label);
        Assert.Equal("New name", Assert.Single(now.Nodes).Node.Label);
    }

    [Fact]
    public async Task WalkAsOf_ANodePlacedOutOfWorkSince_ItsWorkLabelOfThen_TheKeyInAPersonalScope()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var task = new NodeRef(NodeKinds.Task, "T-1");
        // a work source names the task first; a personal edge reaches it
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:work", "C:/work/card.md",
            [new EdgeDraft(new NodeRef(NodeKinds.Fact, "F-1"), EdgeKinds.Cites, task)],
            ChangeContext.Owner, Ct, [new NodeDraft(task, "work name")]);
        // the mirror's edge: its class follows its ends when the task is placed
        await h.Graph.ReplaceEdgesAsync(h.Personal, TaskLinkMirror.Origin, TaskLinkMirror.SourceOf("DEMO"),
            [new EdgeDraft(D("a"), EdgeKinds.Names, task)],
            ChangeContext.Owner, Ct);
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        await h.Graph.PlaceNodesAsync(h.Personal, [task], TaskLinkMirror.Origin, ChangeContext.Owner, Ct);

        var start = await h.Graph.WalkAsOfAsync(Q(task, [h.Personal]), t0, Ct);
        var walked = await h.Graph.WalkAsOfAsync(Q(D("a"), [h.Personal]), t0, Ct);
        var both = await h.Graph.WalkAsOfAsync(Q(task, [h.Personal, h.Work]), t0, Ct);

        Assert.Equal(("T-1", "T-1"), (start.Start.Label, Assert.Single(walked.Nodes).Node.Label));
        Assert.Equal("work name", both.Start.Label); // positive control: a scope that sees the work organisation
    }

    // the unresolved flag and fingerprint a work source left on a node since placed out of work stay hidden from a
    // personal scope
    [Fact]
    public async Task
        WalkAsOf_ANodePlacedOutOfWorkSince_ItsWorkFlagAndFingerprintOfThen_TheCurrentOnesInAPersonalScope()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var task = new NodeRef(NodeKinds.Task, "T-1");
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:work", "C:/work/card.md",
            [new EdgeDraft(new NodeRef(NodeKinds.Fact, "F-1"), EdgeKinds.Cites, task)],
            ChangeContext.Owner, Ct, [new NodeDraft(task, "T-1", true)]);
        await h.Graph.SetFingerprintAsync(task, "work", ChangeContext.Owner, Ct);
        // the mirror's edge: its class follows its ends when the task is placed
        await h.Graph.ReplaceEdgesAsync(h.Personal, TaskLinkMirror.Origin, TaskLinkMirror.SourceOf("DEMO"),
            [new EdgeDraft(D("a"), EdgeKinds.Names, task)],
            ChangeContext.Owner, Ct);
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        await h.Graph.PlaceNodesAsync(h.Personal, [task], TaskLinkMirror.Origin, ChangeContext.Owner, Ct);
        await h.Graph.SetFingerprintAsync(task, "now", ChangeContext.Owner, Ct);

        var start = (await h.Graph.WalkAsOfAsync(Q(task, [h.Personal]), t0, Ct)).Start;
        var walked = Assert.Single((await h.Graph.WalkAsOfAsync(Q(D("a"), [h.Personal]), t0, Ct)).Nodes).Node;
        var both = (await h.Graph.WalkAsOfAsync(Q(task, [h.Personal, h.Work]), t0, Ct)).Start;

        Assert.Equal(("now", false), (start.Fingerprint, start.IsUnresolved));
        Assert.Equal(("now", false), (walked.Fingerprint, walked.IsUnresolved));
        Assert.Equal(("work", true),
            (both.Fingerprint, both.IsUnresolved)); // positive control: a scope that sees the work organisation
    }

    [Fact]
    public async Task WalkAsOf_InvisibleFactRefused()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var fact = new NodeRef(NodeKinds.Fact, "F-1");
        await Edges(h, h.Personal, "1.md", (D("a"), EdgeKinds.Names, fact), (fact, EdgeKinds.Cites, D("behind")),
            (D("a"), EdgeKinds.Names, D("b")));
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        AdmitNodes noFacts = (nodes, _) =>
            Task.FromResult<IReadOnlySet<long>>(nodes.Where(n => n.Ref.Kind != NodeKinds.Fact).Select(n => n.Id)
                .ToHashSet());

        var then = await h.Graph.WalkAsOfAsync(Q(D("a"), [h.Personal], 2, noFacts), t0, Ct);
        var all = await h.Graph.WalkAsOfAsync(Q(D("a"), [h.Personal], 2), t0, Ct);

        Assert.Equal(["b"], Keys(then));
        Assert.False(then.NodesCapped);
        Assert.Equal(["F-1", "b", "behind"], Keys(all)); // positive control: by level, then by id
    }

    [Fact]
    public async Task WalkAsOf_InvisibleFocus_NotFound()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var fact = new NodeRef(NodeKinds.Fact, "F-1");
        await Edges(h, h.Personal, "1.md", (fact, EdgeKinds.Cites, D("a")));
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        AdmitNodes noFacts = (nodes, _) =>
            Task.FromResult<IReadOnlySet<long>>(nodes.Where(n => n.Ref.Kind != NodeKinds.Fact).Select(n => n.Id)
                .ToHashSet());

        var refused = await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Graph.WalkAsOfAsync(Q(fact, [h.Personal], admit: noFacts), t0, Ct));

        Assert.Equal("node fact:F-1 does not exist", refused.Message);
        Assert.Equal(["a"], Keys(await h.Graph.WalkAsOfAsync(Q(fact, [h.Personal]), t0, Ct)));
        // before it existed
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Graph.WalkAsOfAsync(Q(fact, [h.Personal]), t0.AddMinutes(-5), Ct));
    }

    [Fact]
    public async Task WalkAsOf_NowWorkNode_NotInPersonalScope()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var w5 = new NodeRef(NodeKinds.Task, "W-5");
        // t0: a personal file cites task:W-5, so the node is created personal
        await Edges(h, h.Personal, "f.md", (D("f"), EdgeKinds.Cites, w5));
        var t0 = h.Db.Time.GetUtcNow();
        // t1: the edge is removed (it stays personal: removed before the raise)
        Tick(h);
        await Edges(h, h.Personal, "f.md");
        // t2: the mirror raises the node to work-class
        Tick(h);
        await h.Graph.UpsertNodesAsync(h.Work, [new NodeDraft(w5, w5.Key)], ChangeContext.Owner, Ct);
        var f = (await h.Graph.NodeAsync(D("f"), Ct))!;
        var task = (await h.Graph.NodeAsync(w5, Ct))!;
        Assert.Equal(h.Work, task.OrgId);

        var personal = await h.Graph.WalkAsOfAsync(Q(D("f"), [h.Personal]), t0, Ct);
        var personalEdges = await h.Graph.EdgesAmongAsOfAsync([f.Id, task.Id], null, [h.Personal], [], 10, t0, Ct);
        var both = await h.Graph.WalkAsOfAsync(Q(D("f"), [h.Personal, h.Work]), t0, Ct);
        var bothEdges = await h.Graph.EdgesAmongAsOfAsync([f.Id, task.Id], null, [h.Personal, h.Work], [], 10, t0, Ct);

        Assert.Empty(personal.Nodes);
        Assert.False(personal.NodesCapped);
        Assert.Equal((0, 0), (personalEdges.Total, personalEdges.Edges.Count));
        await Assert.ThrowsAsync<NotFoundException>(() => h.Graph.WalkAsOfAsync(Q(w5, [h.Personal]), t0, Ct));
        Assert.Equal(["W-5"], Keys(both));
        Assert.Equal(1, bothEdges.Total);
    }

    [Fact]
    public async Task ChangeInstants_StepBackAndForth()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Edges(h, h.Personal, "1.md", (D("a"), EdgeKinds.Names, D("b")));
        var t0 = h.Db.Time.GetUtcNow();
        var t1 = Tick(h);
        await Edges(h, h.Personal, "2.md", (D("a"), EdgeKinds.Names, D("c")));
        var t2 = Tick(h);
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(D("b"), "Renamed")], ChangeContext.Owner, Ct);
        Tick(h);
        await Edges(h, h.Personal, "3.md", (D("x"), EdgeKinds.Names, D("y"))); // not around the set
        var ids = new List<long>();
        foreach (var k in new[] { "a", "b", "c" })
            ids.Add((await h.Graph.NodeAsync(D(k), Ct))!.Id);

        var mid = await h.Graph.ChangeInstantsAsync(ids, [h.Personal], t1, 20, Ct);
        var end = await h.Graph.ChangeInstantsAsync(ids, [h.Personal], t2.AddSeconds(1), 20, Ct);
        var one = await h.Graph.ChangeInstantsAsync(ids, [h.Personal], t2.AddSeconds(1), 1, Ct);

        Assert.Equal([t0], mid.Before);
        Assert.Equal([t2], mid.After);
        Assert.Equal([t2, t1, t0], end.Before);
        Assert.Empty(end.After);
        Assert.Equal([t2], one.Before);
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.ChangeInstantsAsync(ids, [h.Personal], t1, 21, Ct));
    }

    // a node's own row before the first edge of the set reaches it is no instant to step onto: nothing drawn changes
    [Fact]
    public async Task ChangeInstants_NodeRowsCountFromTheEdgeThatReachesIt()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Edges(h, h.Personal, "1.md", (D("a"), EdgeKinds.Names, D("b")));
        var t0 = h.Db.Time.GetUtcNow();
        var t1 = Tick(h);
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(D("c"), "c")], ChangeContext.Owner, Ct);
        h.Db.Time.Advance(TimeSpan.FromMilliseconds(3));
        var t2 = h.Db.Time.GetUtcNow();
        await Edges(h, h.Personal, "2.md", (D("a"), EdgeKinds.Names, D("c")));
        var t3 = Tick(h);
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(D("c"), "c renamed")], ChangeContext.Owner, Ct);
        Tick(h);
        var ids = new Dictionary<string, long>();
        foreach (var k in new[] { "a", "b", "c" })
            ids[k] = (await h.Graph.NodeAsync(D(k), Ct))!.Id;
        long[] all = [ids["a"], ids["b"], ids["c"]];

        var atLink = await h.Graph.ChangeInstantsAsync(all, [h.Personal], t2, 20, Ct, all, ids["a"]);
        var before = await h.Graph.ChangeInstantsAsync(all, [h.Personal], t0.AddSeconds(30), 20, Ct,
            [ids["a"], ids["b"]], ids["a"]);

        Assert.Equal([t0], atLink.Before);
        Assert.Equal([t3], atLink.After); // positive control: c's own row once an edge reaches it
        Assert.Equal([t2], before.After); // c is not drawn then: its own rows are no step from there
        Assert.DoesNotContain(t1, atLink.Before.Concat(before.After));
    }

    [Fact]
    public async Task ChangeInstants_OtherOrgEdge_NoInstant()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(D("p"), "p"), new NodeDraft(D("q"), "q")],
            ChangeContext.Owner, Ct);
        var t = Tick(h);
        // a work-class edge between two personal nodes: the nodes keep their organisation and write no row
        await Edges(h, h.Work, "w.md", (D("p"), EdgeKinds.Names, D("q")));
        Tick(h);
        var ids = new List<long>
            { (await h.Graph.NodeAsync(D("p"), Ct))!.Id, (await h.Graph.NodeAsync(D("q"), Ct))!.Id };

        var personal = await h.Graph.ChangeInstantsAsync(ids, [h.Personal], t.AddSeconds(-1), 20, Ct);
        var both = await h.Graph.ChangeInstantsAsync(ids, [h.Personal, h.Work], t.AddSeconds(-1), 20, Ct);

        Assert.DoesNotContain(t, personal.After);
        Assert.Contains(t, both.After);
    }

    // a task node placed out of a work organisation must not list its work rows' instants to a personal scope
    [Fact]
    public async Task ChangeInstants_ANodePlacedOutOfWorkSince_ItsWorkRowsNoInstantInAPersonalScope()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var task = new NodeRef(NodeKinds.Task, "T-1");
        EdgeDraft[] cites = [new(new NodeRef(NodeKinds.Fact, "F-1"), EdgeKinds.Cites, task)];
        var created = h.Db.Time.GetUtcNow();
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:work", "C:/work/card.md", cites, ChangeContext.Owner, Ct);
        var renamed = Tick(h);
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:work", "C:/work/card.md", cites, ChangeContext.Owner, Ct,
            [new NodeDraft(task, "work name")]);
        var placed = Tick(h);
        await h.Graph.PlaceNodesAsync(h.Personal, [task], TaskLinkMirror.Origin, ChangeContext.Owner, Ct);
        Tick(h);
        var ids = new List<long> { (await h.Graph.NodeAsync(task, Ct))!.Id };

        var personal = await h.Graph.ChangeInstantsAsync(ids, [h.Personal], created.AddSeconds(-1), 20, Ct);
        var both = await h.Graph.ChangeInstantsAsync(ids, [h.Personal, h.Work], created.AddSeconds(-1), 20, Ct);

        Assert.Equal([placed], personal.After);
        Assert.Equal([created, renamed, placed],
            both.After); // positive control: a scope that sees the work organisation
    }
}
