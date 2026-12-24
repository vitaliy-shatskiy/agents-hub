using AgentsHub.Atlas.Domain;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;

namespace AgentsHub.Atlas.Tests;

public sealed class AtlasAsOfTests
{
    private const string EfModel = "parser:ef-model";

    private static readonly AdmitNodes All = (nodes, _) =>
        Task.FromResult<IReadOnlySet<long>>(nodes.Select(n => n.Id).ToHashSet());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NodeRef T(string key)
    {
        return new NodeRef(NodeKinds.Table, key);
    }

    private static EdgeDraft Ref(string from, string to)
    {
        return new EdgeDraft(T(from), EdgeKinds.References, T(to));
    }

    private static Task<EdgeDiff> Write(AtlasTestHost h, string slot, IReadOnlyList<EdgeDraft> edges,
        IReadOnlyList<NodeAttrDraft>? attrs = null, long? org = null)
    {
        return h.Graph.ReplaceEdgesAsync(org ?? h.Personal, EfModel, "C:/cafe/" + slot, edges, null, attrs ?? [],
            ChangeContext.Owner, Ct);
    }

    private static Task<AtlasGenerationView> Record(AtlasTestHost h, DateTimeOffset startedAt, params long[] orgs)
    {
        return h.Generations.RecordAsync(
            new AtlasGenerationDraft(AtlasGeneration.ByPush, startedAt,
                orgs.ToDictionary(o => o, _ => AtlasOrgCounts.Zero), 0, 0),
            ChangeContext.Owner, Ct);
    }

    private static AtlasService Service(AtlasTestHost h)
    {
        return new AtlasService(h.Graph, h.Ubt, h.Generations, new AtlasViewOptions(Time: h.Db.Time));
    }

    private static AtlasScope Scope(params long[] orgs)
    {
        return new AtlasScope(orgs, All, "test");
    }

    private static DateTimeOffset Tick(AtlasTestHost h)
    {
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        return h.Db.Time.GetUtcNow();
    }

    private static string Keys(AtlasSet s)
    {
        return string.Join(",", s.Nodes.Select(n => n.Node.Ref.Key));
    }

    [Fact]
    public async Task SetAt_InsideAPush_ShowsTheWholePush()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await Write(h, "old.cs", [Ref("old_A", "old_B")]);
        var first = await Record(h, h.Db.Time.GetUtcNow(), h.Personal);
        var started = Tick(h);
        await Write(h, "one.cs", [Ref("one_A", "one_B")]);
        var inside = Tick(h);
        Tick(h); // the second slot is written after the instant (an instant sees what was written at it)
        await Write(h, "two.cs", [Ref("two_A", "two_B")]);
        Tick(h);
        var push = await Record(h, started, h.Personal);

        var atInside = await Service(h).ViewAsync(AtlasView.DataModel, Scope(h.Personal), inside, Ct);
        var before =
            await Service(h).ViewAsync(AtlasView.DataModel, Scope(h.Personal), started.AddMilliseconds(-1), Ct);
        var half = await h.Graph.ParsedSetAtAsync([EfModel], null, [h.Personal], inside, 2000, 6000, Ct);

        Assert.Equal("old_A,old_B,one_A,one_B,two_A,two_B", Keys(atInside));
        Assert.Equal((push.At, push.Id), (atInside.AsOf, atInside.Generation?.Id));
        Assert.Equal("old_A,old_B,one_A,one_B", string.Join(",", half.Nodes.Select(n => n.Node.Ref.Key)));
        Assert.Equal(("old_A,old_B", first.Id), (Keys(before), before.Generation?.Id));
        Assert.Equal(started.AddMilliseconds(-1), before.AsOf);
    }

    [Fact]
    public async Task SetAt_InsideOverlappingRuns_MovesPastBoth()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        var startA = Tick(h);
        await Write(h, "a.cs", [Ref("a_1", "a_2")]);
        var inside = Tick(h);
        var startB = Tick(h);
        await Write(h, "b1.cs", [Ref("b_1", "b_2")]);
        Tick(h);
        await Record(h, startA, h.Personal);
        Tick(h);
        await Write(h, "b2.cs", [Ref("b_3", "b_4")]);
        Tick(h);
        var b = await Record(h, startB, h.Personal);

        var set = await Service(h).ViewAsync(AtlasView.DataModel, Scope(h.Personal), inside, Ct);

        Assert.Equal("a_1,a_2,b_1,b_2,b_3,b_4", Keys(set));
        Assert.Equal((b.At, b.Id), (set.AsOf, set.Generation?.Id));
    }

    [Fact]
    public async Task AsOf_AnotherScopesRun_DoesNotMoveTheInstant()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await Write(h, "p.cs", [Ref("p_A", "p_B")]);
        var started = Tick(h);
        await Write(h, "w1.cs", [Ref("w_A", "w_B")], org: h.Work);
        var inside = Tick(h);
        Tick(h);
        var work = await Record(h, started, h.Work);

        var personal = await Service(h).ViewAsync(AtlasView.DataModel, Scope(h.Personal), inside, Ct);
        var both = await Service(h).ViewAsync(AtlasView.DataModel, Scope(h.Personal, h.Work), inside, Ct);

        Assert.Equal((inside, null), (personal.AsOf, personal.Generation?.Id));
        Assert.Equal("p_A,p_B", Keys(personal));
        Assert.Equal((work.At, work.Id), (both.AsOf, both.Generation?.Id));
    }

    [Fact]
    public async Task View_AsOf_EqualsSetAt_NoSourceChangedMark()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await Write(h, "Model.cs", [Ref("ord_Order", "ord_Customer")],
            [new NodeAttrDraft(T("ord_Order"), """{"module":"Core"}""", 4)]);
        await h.Graph.UpsertNodesAsync(h.Personal,
            [new NodeDraft(new NodeRef(NodeKinds.File, "C:/cafe/Model.cs"), "Model.cs")], ChangeContext.Owner, Ct);
        await Record(h, h.Db.Time.GetUtcNow(), h.Personal);
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        await Write(h, "Model.cs", [Ref("ord_Order", "ord_Line")],
            [new NodeAttrDraft(T("ord_Order"), """{"module":"Orders"}""", 5)]);
        Tick(h);
        await h.Graph.SetFingerprintAsync(new NodeRef(NodeKinds.File, "C:/cafe/Model.cs"), "changed",
            ChangeContext.Owner, Ct);

        var then = await Service(h).ViewAsync(AtlasView.DataModel, Scope(h.Personal), t0, Ct);
        var graph = await h.Graph.ParsedSetAtAsync(AtlasViews.Def(AtlasView.DataModel).Origins,
            AtlasViews.Def(AtlasView.DataModel).NodeKinds, [h.Personal], t0,
            AtlasViews.NodeCap, AtlasViews.EdgeCap, Ct);
        var live = await Service(h).ViewAsync(AtlasView.DataModel, Scope(h.Personal), null, Ct);

        Assert.Equal(graph.Nodes.Select(n => (n.Node.Id, n.Node.Label)),
            then.Nodes.Select(n => (n.Node.Id, n.Node.Label)));
        Assert.Equal(graph.Edges.Select(e => e.Edge.Id), then.Edges.Select(e => e.Edge.Id));
        var order = Assert.Single(then.Nodes, n => n.Node.Ref.Key == "ord_Order");
        Assert.Equal(("""{"module":"Core"}""", 4, null), (order.Attrs.Single().Json, order.Line, order.SourceChanged));
        Assert.Equal("ord_Order,ord_Customer", Keys(then));
        Assert.NotNull(Assert.Single(live.Nodes, n => n.Node.Ref.Key == "ord_Order").SourceChanged);
        Assert.Null(live.AsOf);
    }

    [Fact]
    public async Task NodeSource_PrefersTheImplementsEdge()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        // the snapshot's reference is written first: the lower edge id
        await Write(h, "Migrations/CafeDbContextModelSnapshot.cs", [Ref("menu_Drink", "menu_Cup")]);
        await h.Graph.ReplaceEdgesAsync(h.Personal, EfModel, "C:/cafe/Menu/MenuDbContext.cs",
        [
            new EdgeDraft(new NodeRef(NodeKinds.File, "C:/cafe/Menu/MenuDbContext.cs"), EdgeKinds.Implements,
                T("menu_Drink"))
        ], null, [], ChangeContext.Owner, Ct);
        var at = h.Db.Time.GetUtcNow();
        var service = Service(h);

        foreach (var asOf in new DateTimeOffset?[] { null, at })
        {
            var view = await service.ViewAsync(AtlasView.DataModel, Scope(h.Personal), asOf, Ct);
            var detail = await service.NodeAsync(AtlasView.DataModel, T("menu_Drink"), Scope(h.Personal), asOf, null,
                100, Ct);

            Assert.Equal("C:/cafe/Menu/MenuDbContext.cs",
                Assert.Single(view.Nodes, n => n.Node.Ref.Key == "menu_Drink").SourcePath);
            Assert.Equal("C:/cafe/Menu/MenuDbContext.cs", detail!.Node.SourcePath);
            Assert.Equal("C:/cafe/Migrations/CafeDbContextModelSnapshot.cs",
                Assert.Single(view.Nodes, n => n.Node.Ref.Key == "menu_Cup").SourcePath);
        }
    }

    [Fact]
    public async Task Node_AsOf_AttrsAndEdgesAsThen_KeysetPages()
    {
        await using var h = await AtlasTestHost.CreateAsync();
        await Write(h, "Model.cs", [Ref("hub", "a"), Ref("hub", "b"), Ref("c", "hub")],
            [new NodeAttrDraft(T("hub"), """{"module":"Core"}""", 3)]);
        var t0 = h.Db.Time.GetUtcNow();
        Tick(h);
        await Write(h, "Model.cs", [Ref("hub", "a"), Ref("hub", "late")],
            [new NodeAttrDraft(T("hub"), """{"module":"Orders"}""", 9)]);
        var service = Service(h);

        var page1 = await service.NodeAsync(AtlasView.DataModel, T("hub"), Scope(h.Personal), t0, null, 2, Ct);
        var page2 = await service.NodeAsync(AtlasView.DataModel, T("hub"), Scope(h.Personal), t0,
            page1!.Edges.Edges[^1].Edge.Id, 2, Ct);
        var lateThen = await service.NodeAsync(AtlasView.DataModel, T("late"), Scope(h.Personal), t0, null, 100, Ct);
        var lateNow = await service.NodeAsync(AtlasView.DataModel, T("late"), Scope(h.Personal), null, null, 100, Ct);
        var personalOnly = await service.NodeAsync(AtlasView.DataModel, T("hub"), Scope(h.Work), t0, null, 100, Ct);

        Assert.Equal(("""{"module":"Core"}""", 3), (page1.Node.Attrs.Single().Json, page1.Node.Line));
        Assert.Equal((3, true, 2), (page1.Edges.Total, page1.Edges.HasMore, page1.Edges.Edges.Count));
        Assert.Equal((3, false), (page2!.Edges.Total, page2.Edges.HasMore));
        Assert.Equal(["a", "b", "c"],
            page1.Edges.Edges.Concat(page2.Edges.Edges).Select(e => e.Other.Ref.Key).Order(StringComparer.Ordinal));
        Assert.Equal(3, page1.Edges.Edges.Concat(page2.Edges.Edges).Select(e => e.Edge.Id).Distinct().Count());
        Assert.Equal(3, page1.Edges.ByKind[EdgeKinds.References]);
        Assert.Null(lateThen);
        Assert.NotNull(lateNow);
        Assert.Null(personalOnly);
    }
}