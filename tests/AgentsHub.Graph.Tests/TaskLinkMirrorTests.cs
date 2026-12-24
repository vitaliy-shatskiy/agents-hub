using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.Extensions.Logging;

namespace AgentsHub.Graph.Tests;

/// <summary>Task links mirrored into the graph, each end in its own organisation.</summary>
public sealed class TaskLinkMirrorTests
{
    /// <summary>Live task nodes outside their task's organisation.</summary>
    private const string StraySql = """
                                    SELECT COUNT(*) FROM graph_Node n
                                    JOIN ubt_Task t JOIN ubt_Project p ON p.Id = t.ProjectId
                                    WHERE n.Kind = 'task' AND n.IsRemoved = 0 AND n.Key = p.Key || '-' || t.Number AND n.OrgId <> t.OrgId
                                    """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NodeRef T(string id)
    {
        return new NodeRef(NodeKinds.Task, id);
    }

    /// <summary>Projects DEMO (personal) and WK (work), <paramref name="tasks" /> tasks in each.</summary>
    private static async Task<(GraphTestHost Host, TaskLinkMirror Mirror)> CreateAsync(int tasks = 3)
    {
        var h = await GraphTestHost.CreateAsync();
        await h.Ubt.CreateProjectAsync(h.Personal, "DEMO", "Demo", ChangeContext.Owner, Ct);
        await h.Ubt.CreateProjectAsync(h.Work, "WK", "Client work", ChangeContext.Owner, Ct);
        for (var i = 1; i <= tasks; i++)
        {
            await h.Ubt.CreateTaskAsync(new NewTask("DEMO", $"demo {i}"), ChangeContext.Owner, Ct);
            await h.Ubt.CreateTaskAsync(new NewTask("WK", $"wk {i}"), ChangeContext.Owner, Ct);
        }

        return (h, new TaskLinkMirror(h.Graph, h.Ubt));
    }

    /// <summary>The live mirrored edges as (from, kind, to, edge organisation), ordered.</summary>
    private static async Task<List<(string From, string Kind, string To, long Org)>> MirroredAsync(GraphTestHost h)
    {
        var all = new List<(string, string, string, long)>();
        foreach (var node in new[] { "DEMO", "WK" }.SelectMany(p => Enumerable.Range(1, 6).Select(i => $"{p}-{i}")))
        {
            if (await h.Graph.NodeAsync(T(node), Ct) is null)
                continue;
            var page = await h.Graph.NodeEdgesAsync(T(node), [h.Personal, h.Work], null, 200, Ct);
            all.AddRange(page.Edges.Where(e => e.Outgoing && e.Edge.Origin == TaskLinkMirror.Origin)
                .Select(e => (e.Edge.From.Key, e.Edge.Kind, e.Edge.To.Key, e.Edge.OrgId)));
        }

        return [.. all.Distinct().Order()];
    }

    [Fact]
    public async Task Mirror_BlocksAndWaitsFor_NormalisedToBlocks()
    {
        var (h, mirror) = await CreateAsync();
        await using var _ = h;
        await h.Ubt.AddLinkAsync(new TaskRef("DEMO-1"), new TaskRef("DEMO-2"), LinkTypes.Blocks, ChangeContext.Owner, Ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DEMO-2"), new TaskRef("DEMO-3"), LinkTypes.ConditionalBlocks,
            ChangeContext.Owner, Ct);
        // the third task waits for the first, which therefore blocks it
        await h.Ubt.AddLinkAsync(new TaskRef("DEMO-3"), new TaskRef("DEMO-1"), LinkTypes.WaitsFor, ChangeContext.Owner, Ct);

        var run = await mirror.ReconcileAsync(ChangeContext.Hub, Ct);

        Assert.Equal([
            ("DEMO-1", EdgeKinds.Blocks, "DEMO-2", h.Personal), ("DEMO-1", EdgeKinds.Blocks, "DEMO-3", h.Personal),
            ("DEMO-2", EdgeKinds.Blocks, "DEMO-3", h.Personal)
        ], await MirroredAsync(h));
        Assert.Equal((2, 3, 0, 0, 0), (run.Projects, run.Added, run.Removed, run.CrossOrg, run.SlotsEmptied));
        Assert.Empty(run.Placed);
    }

    [Fact]
    public async Task Mirror_ParentChild_IsHolds_ParentToChild()
    {
        var (h, mirror) = await CreateAsync();
        await using var _ = h;
        await h.Ubt.AddLinkAsync(new TaskRef("DEMO-1"), new TaskRef("DEMO-2"), LinkTypes.ParentChild, ChangeContext.Owner,
            Ct);

        await mirror.ReconcileAsync(ChangeContext.Hub, Ct);

        Assert.Equal([("DEMO-1", EdgeKinds.Holds, "DEMO-2", h.Personal)], await MirroredAsync(h));
    }

    /// <summary>A work fact cites a personal task first, so its node is created work-class.</summary>
    private static async Task CiteFromWorkAsync(GraphTestHost h, string task)
    {
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:fact-task-ids", "C:/work/memory/card.md",
            [new EdgeDraft(new NodeRef(NodeKinds.Fact, "F-1"), EdgeKinds.Cites, T(task))], ChangeContext.Hub, Ct,
            [new NodeDraft(T(task), "work name")]);
        var node = (await h.Graph.NodeAsync(T(task), Ct))!;
        Assert.Equal((h.Work, "work name"),
            (node.OrgId, node.Label)); // positive control: the end starts work-class, named by the work source
    }

    [Fact]
    public async Task Mirror_EndAWorkSourceCreated_PlacedInItsTasksOrganisation_ThePersonalScopeSeesTheLink()
    {
        var (h, mirror) = await CreateAsync();
        await using var _ = h;
        await CiteFromWorkAsync(h, "DEMO-2");
        await h.Ubt.AddLinkAsync(new TaskRef("DEMO-1"), new TaskRef("DEMO-2"), LinkTypes.ParentChild, ChangeContext.Owner,
            Ct);

        await mirror.ReconcileAsync(ChangeContext.Hub, Ct);

        Assert.Equal((h.Personal, "DEMO-2"),
            ((await h.Graph.NodeAsync(T("DEMO-2"), Ct))!.OrgId, (await h.Graph.NodeAsync(T("DEMO-2"), Ct))!.Label));
        var edge = Assert.Single((await h.Graph.NodeEdgesAsync(T("DEMO-1"), [h.Personal], null, 10, Ct)).Edges);
        Assert.Equal(("DEMO-2", EdgeKinds.Holds, h.Personal), (edge.Other.Ref.Key, edge.Edge.Kind, edge.Edge.OrgId));
        // the work citation stays work-class: only a scope that sees the work organisation lists it
        Assert.DoesNotContain((await h.Graph.NodeEdgesAsync(T("DEMO-2"), [h.Personal], null, 10, Ct)).Edges,
            e => e.Edge.Kind == EdgeKinds.Cites);
        var cites = Assert.Single((await h.Graph.NodeEdgesAsync(T("DEMO-2"), [h.Personal, h.Work], null, 10, Ct)).Edges,
            e => e.Edge.Kind == EdgeKinds.Cites);
        Assert.Equal(h.Work, cites.Edge.OrgId);
    }

    [Fact]
    public async Task Mirror_EdgeWrittenWhileItsEndWasWork_PersonalOnTheNextRun_ThenWritesNothing()
    {
        var (h, mirror) = await CreateAsync();
        await using var _ = h;
        await CiteFromWorkAsync(h, "DEMO-2");
        await h.Ubt.AddLinkAsync(new TaskRef("DEMO-1"), new TaskRef("DEMO-2"), LinkTypes.ParentChild, ChangeContext.Owner,
            Ct);
        // an edge that took its work end's class
        await h.Graph.ReplaceEdgesAsync(h.Personal, TaskLinkMirror.Origin, TaskLinkMirror.SourceOf("DEMO"),
            [new EdgeDraft(T("DEMO-1"), EdgeKinds.Holds, T("DEMO-2"))], ChangeContext.Hub, Ct);
        Assert.Equal([("DEMO-1", EdgeKinds.Holds, "DEMO-2", h.Work)], await MirroredAsync(h));

        var run = await mirror.ReconcileAsync(ChangeContext.Hub, Ct);

        Assert.Equal([("DEMO-1", EdgeKinds.Holds, "DEMO-2", h.Personal)], await MirroredAsync(h));
        Assert.Equal((0, 0), (run.Added, run.Removed));
        var seq = (await h.Db.LogAsync()).Max(r => r.Seq);
        await mirror.ReconcileAsync(ChangeContext.Hub, Ct);
        Assert.Equal(seq, (await h.Db.LogAsync()).Max(r => r.Seq));
    }

    [Fact]
    public async Task Mirror_TaskNodeAWorkSourceCreated_NoLink_PlacedInItsTasksOrganisation_LabelAndFlagReset()
    {
        var (h, mirror) = await CreateAsync();
        await using var _ = h;
        await CiteFromWorkAsync(h, "DEMO-3");
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:fact-task-ids", "C:/work/memory/other.md",
            [new EdgeDraft(new NodeRef(NodeKinds.Fact, "F-2"), EdgeKinds.Cites, T("DEMO-3"))], ChangeContext.Hub, Ct,
            [new NodeDraft(T("DEMO-3"), "work name", true)]);
        Assert.True((await h.Graph.NodeAsync(T("DEMO-3"), Ct))!
            .IsUnresolved); // positive control: flagged by the work source
        Assert.Equal(1, await h.Db.ScalarAsync(StraySql));
        var plan = new TaskNodePlacement("DEMO-3", h.Work, h.Personal);
        Assert.Equal([plan], await mirror.StrayTaskNodesAsync(Ct));

        var run = await mirror.ReconcileAsync(ChangeContext.Hub, Ct);

        Assert.Equal([plan], run.Placed);
        var node = (await h.Graph.NodeAsync(T("DEMO-3"), Ct))!;
        Assert.Equal((h.Personal, "DEMO-3", false), (node.OrgId, node.Label, node.IsUnresolved));
        Assert.Equal(0, await h.Db.ScalarAsync(StraySql));
        Assert.Empty(await mirror.StrayTaskNodesAsync(Ct));
        // the work citations stay work-class
        var cites = (await h.Graph.NodeEdgesAsync(T("DEMO-3"), [h.Personal, h.Work], null, 10, Ct)).Edges;
        Assert.Equal([h.Work, h.Work], cites.Select(e => e.Edge.OrgId));
        Assert.Empty((await h.Graph.NodeEdgesAsync(T("DEMO-3"), [h.Personal], null, 10, Ct)).Edges);
        var seq = (await h.Db.LogAsync()).Max(r => r.Seq);
        Assert.Empty((await mirror.ReconcileAsync(ChangeContext.Hub, Ct)).Placed);
        Assert.Equal(seq, (await h.Db.LogAsync()).Max(r => r.Seq));
    }

    [Fact]
    public async Task Mirror_WorkTasksNode_StaysWork_OneAPersonalSourceCreated_RaisedToWork()
    {
        var (h, mirror) = await CreateAsync();
        await using var _ = h;
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:fact-task-ids", "C:/work/memory/card.md",
            [new EdgeDraft(new NodeRef(NodeKinds.Fact, "F-1"), EdgeKinds.Cites, T("WK-1"))], ChangeContext.Hub, Ct,
            [new NodeDraft(T("WK-1"), "work name")]);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:fact-task-ids", "C:/personal/memory/card.md",
            [new EdgeDraft(new NodeRef(NodeKinds.Fact, "F-9"), EdgeKinds.Cites, T("WK-2"))], ChangeContext.Hub, Ct);
        Assert.Equal(h.Personal,
            (await h.Graph.NodeAsync(T("WK-2"), Ct))!.OrgId); // positive control: a personal source created it

        var run = await mirror.ReconcileAsync(ChangeContext.Hub, Ct);

        Assert.Equal([new TaskNodePlacement("WK-2", h.Personal, h.Work)], run.Placed);
        var w1 = (await h.Graph.NodeAsync(T("WK-1"), Ct))!;
        Assert.Equal((h.Work, "work name"), (w1.OrgId, w1.Label));
        Assert.Equal(h.Work, (await h.Graph.NodeAsync(T("WK-2"), Ct))!.OrgId);
        // raised: the personal scope no longer sees the node, and its edge followed it
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Graph.NodeEdgesAsync(T("WK-2"), [h.Personal], null, 10, Ct));
        Assert.Equal(h.Work,
            Assert.Single((await h.Graph.NodeEdgesAsync(T("WK-2"), [h.Personal, h.Work], null, 10, Ct)).Edges).Edge
                .OrgId);
    }

    [Fact]
    public async Task Mirror_TaskNodeNamingNoTask_Untouched()
    {
        var (h, mirror) = await CreateAsync();
        await using var _ = h;
        // a missing number, an unknown project, a spelling that only parses as a task's: none names a task
        foreach (var key in new[] { "DEMO-99", "ZZ-1", "DEMO-01" })
            await CiteFromWorkAsync(h, key);
        await CiteFromWorkAsync(h, "DEMO-1"); // positive control: one that names a task, in the same run

        var run = await mirror.ReconcileAsync(ChangeContext.Hub, Ct);

        Assert.Equal([new TaskNodePlacement("DEMO-1", h.Work, h.Personal)], run.Placed);
        foreach (var key in new[] { "DEMO-99", "ZZ-1", "DEMO-01" })
        {
            var node = (await h.Graph.NodeAsync(T(key), Ct))!;
            Assert.Equal((h.Work, "work name"), (node.OrgId, node.Label));
        }
    }

    private static List<string> Warnings(LogCapture logs)
    {
        return
        [
            .. logs.Entries.Where(e => e.Level == LogLevel.Warning && e.Category == typeof(TaskLinkMirror).FullName)
                .Select(e => e.Message)
        ];
    }

    private static string Moved(string key, long from, long to)
    {
        return $"task node {key} moved from organisation {from} to {to}, the organisation of its UBT task";
    }

    // moves already made must be logged even when a later step fails
    [Fact]
    public async Task Mirror_FailsAfterPlacing_TheMovesStillLogged()
    {
        var (h, _) = await CreateAsync();
        await using var _h = h;
        await CiteFromWorkAsync(h, "DEMO-1");
        await CiteFromWorkAsync(h, "DEMO-2");
        await h.Ubt.AddLinkAsync(new TaskRef("DEMO-1"), new TaskRef("DEMO-3"), LinkTypes.Blocks, ChangeContext.Owner, Ct);
        using var logs = new LogCapture();
        using var factory = LoggerFactory.Create(b => b.AddProvider(logs));
        var (graph, spy) = MirrorSpyGraph.Over(h.Graph);
        spy.FailOn = nameof(IGraphService.ReplaceEdgesAsync);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new TaskLinkMirror(graph, h.Ubt, factory.CreateLogger<TaskLinkMirror>()).ReconcileAsync(ChangeContext.Hub,
                Ct));

        Assert.Equal(h.Personal, (await h.Graph.NodeAsync(T("DEMO-2"), Ct))!.OrgId); // the move committed
        Assert.Equal([Moved("DEMO-1", h.Work, h.Personal), Moved("DEMO-2", h.Work, h.Personal)], Warnings(logs));
    }

    [Fact]
    public async Task Mirror_PlaceBatchOfOne_EachNodeItsOwnWrite_EveryNodePlaced()
    {
        var (h, _) = await CreateAsync();
        await using var _h = h;
        foreach (var key in new[] { "DEMO-1", "DEMO-2", "DEMO-3" })
            await CiteFromWorkAsync(h, key);
        using var logs = new LogCapture();
        using var factory = LoggerFactory.Create(b => b.AddProvider(logs));
        var (graph, spy) = MirrorSpyGraph.Over(h.Graph);

        var run =
            await new TaskLinkMirror(graph, h.Ubt, factory.CreateLogger<TaskLinkMirror>(), 1).ReconcileAsync(
                ChangeContext.Hub, Ct);

        Assert.Equal([1, 1, 1], spy.Batches);
        Assert.Equal(3, run.Placed.Count);
        Assert.Equal(0, await h.Db.ScalarAsync(StraySql));
        // every move logged, and the counts the graph returned match the plan: no other Warning
        Assert.Equal(
            [Moved("DEMO-1", h.Work, h.Personal), Moved("DEMO-2", h.Work, h.Personal), Moved("DEMO-3", h.Work, h.Personal)],
            Warnings(logs));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TaskLinkMirror(graph, h.Ubt, placeBatch: 0));
    }

    // planned moves must not be reported as made when the graph made fewer
    [Fact]
    public async Task Mirror_GraphPlacesFewerThanPlanned_Warning()
    {
        var (h, _) = await CreateAsync();
        await using var _h = h;
        await CiteFromWorkAsync(h, "DEMO-1");
        using var logs = new LogCapture();
        using var factory = LoggerFactory.Create(b => b.AddProvider(logs));
        var (graph, spy) = MirrorSpyGraph.Over(h.Graph);
        spy.PlaceNothing = true;

        await new TaskLinkMirror(graph, h.Ubt, factory.CreateLogger<TaskLinkMirror>()).ReconcileAsync(ChangeContext.Hub,
            Ct);

        Assert.Equal(
            [Moved("DEMO-1", h.Work, h.Personal), "the task-link mirror planned 1 task node moves, the graph made 0"],
            Warnings(logs));
    }

    // a removed task node must not be listed as stray and revived by placing
    [Fact]
    public async Task Mirror_RemovedTaskNodeInAForeignOrganisation_NeitherPlacedNorRevived()
    {
        var (h, mirror) = await CreateAsync();
        await using var _ = h;
        await CiteFromWorkAsync(h, "DEMO-1");
        await CiteFromWorkAsync(h, "DEMO-2");
        h.Db.Sql("UPDATE graph_Node SET IsRemoved = 1 WHERE Kind = 'task' AND Key = 'DEMO-2'");
        const string removed =
            "SELECT count(*) FROM graph_Node WHERE Kind = 'task' AND Key = 'DEMO-2' AND IsRemoved = 1 AND OrgId = $o";
        Assert.Equal(1, await h.Db.ScalarAsync(removed, ("$o", h.Work)));

        var run = await mirror.ReconcileAsync(ChangeContext.Hub, Ct);

        Assert.Equal([new TaskNodePlacement("DEMO-1", h.Work, h.Personal)],
            run.Placed); // positive control: the live one, in the same run
        Assert.Equal(1, await h.Db.ScalarAsync(removed, ("$o", h.Work)));
    }

    [Fact]
    public async Task Mirror_OtherType_IsRelates()
    {
        var (h, mirror) = await CreateAsync();
        await using var _ = h;
        await h.Ubt.AddLinkAsync(new TaskRef("DEMO-2"), new TaskRef("DEMO-1"), "duplicates", ChangeContext.Owner, Ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DEMO-3"), new TaskRef("DEMO-1"), "relates", ChangeContext.Owner, Ct);

        await mirror.ReconcileAsync(ChangeContext.Hub, Ct);

        Assert.Equal([("DEMO-2", EdgeKinds.Relates, "DEMO-1", h.Personal), ("DEMO-3", EdgeKinds.Relates, "DEMO-1", h.Personal)],
            await MirroredAsync(h));
    }

    [Fact]
    public async Task Mirror_RemovedLink_EdgeRemoved()
    {
        var (h, mirror) = await CreateAsync();
        await using var _ = h;
        var gone = await h.Ubt.AddLinkAsync(new TaskRef("DEMO-1"), new TaskRef("DEMO-2"), LinkTypes.Blocks,
            ChangeContext.Owner, Ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DEMO-2"), new TaskRef("DEMO-3"), LinkTypes.Blocks, ChangeContext.Owner, Ct);
        await mirror.ReconcileAsync(ChangeContext.Hub, Ct);
        await h.Ubt.RemoveLinkAsync(gone, ChangeContext.Owner, Ct);

        var run = await mirror.ReconcileAsync(ChangeContext.Hub, Ct);

        Assert.Equal([("DEMO-2", EdgeKinds.Blocks, "DEMO-3", h.Personal)], await MirroredAsync(h));
        Assert.Equal((0, 1), (run.Added, run.Removed));
    }

    [Fact]
    public async Task Mirror_SecondRun_WritesNothing()
    {
        var (h, mirror) = await CreateAsync();
        await using var _ = h;
        await h.Ubt.AddLinkAsync(new TaskRef("DEMO-1"), new TaskRef("DEMO-2"), LinkTypes.Blocks, ChangeContext.Owner, Ct);
        await h.Ubt.AddLinkAsync(new TaskRef("DEMO-1"), new TaskRef("WK-1"), "relates", ChangeContext.Owner, Ct);
        await h.Ubt.AddLinkAsync(new TaskRef("WK-2"), new TaskRef("WK-3"), LinkTypes.ParentChild, ChangeContext.Owner,
            Ct);
        await mirror.ReconcileAsync(ChangeContext.Hub, Ct);
        var seq = (await h.Db.LogAsync()).Max(r => r.Seq);
        var slots = await h.Graph.ParsedSourcesOfAsync([TaskLinkMirror.Origin], Ct);

        var again = await mirror.ReconcileAsync(ChangeContext.Hub, Ct);

        Assert.Equal((2, 0, 0, 1, 0), (again.Projects, again.Added, again.Removed, again.CrossOrg, again.SlotsEmptied));
        Assert.Empty(again.Placed);
        Assert.Equal(seq, (await h.Db.LogAsync()).Max(r => r.Seq));
        Assert.Equal(
            [new ParsedSlot(TaskLinkMirror.Origin, "ubt:DEMO", 2), new ParsedSlot(TaskLinkMirror.Origin, "ubt:WK", 1)],
            slots);
        Assert.Equal(slots, await h.Graph.ParsedSourcesOfAsync([TaskLinkMirror.Origin], Ct));
        // per slot: the same edges again change nothing
        var cs = await h.Graph.ReplaceEdgesAsync(h.Personal, TaskLinkMirror.Origin, TaskLinkMirror.SourceOf("DEMO"),
        [
            new EdgeDraft(T("DEMO-1"), EdgeKinds.Blocks, T("DEMO-2")),
            new EdgeDraft(T("DEMO-1"), EdgeKinds.Relates, T("WK-1"))
        ], ChangeContext.Hub, Ct);
        Assert.Equal(new EdgeDiff(0, 0, 2), cs);
    }

    [Fact]
    public async Task Mirror_CrossProjectLink_InTheFromProjectsSlot()
    {
        var (h, mirror) = await CreateAsync();
        await using var _ = h;
        await h.Ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, "PB", "Second personal"),
            ChangeContext.Owner, Ct);
        await h.Ubt.CreateTaskAsync(new NewTask("PB", "pb 1"), ChangeContext.Owner, Ct);
        await h.Ubt.AddLinkAsync(new TaskRef("PB-1"), new TaskRef("DEMO-1"), LinkTypes.Blocks, ChangeContext.Owner, Ct);

        await mirror.ReconcileAsync(ChangeContext.Hub, Ct);

        Assert.Equal([new ParsedSlot(TaskLinkMirror.Origin, "ubt:PB", 1)],
            await h.Graph.ParsedSourcesOfAsync([TaskLinkMirror.Origin], Ct));
        var edge = Assert.Single((await h.Graph.NodeEdgesAsync(T("DEMO-1"), [h.Personal], null, 10, Ct)).Edges);
        Assert.Equal(("PB-1", EdgeKinds.Blocks, "DEMO-1", "ubt:PB", false),
            (edge.Edge.From.Key, edge.Edge.Kind, edge.Edge.To.Key, edge.Edge.SourcePath, edge.Outgoing));
    }

    [Fact]
    public async Task Mirror_CrossOrgLink_EndsKeepTheirOrgs_EdgeIsWork()
    {
        var (h, mirror) = await CreateAsync(5);
        await using var _ = h;
        Assert.Null(await h.Graph.NodeAsync(T("WK-5"), Ct)); // the work task has no graph node yet
        await h.Ubt.AddLinkAsync(new TaskRef("DEMO-1"), new TaskRef("WK-5"), LinkTypes.Blocks, ChangeContext.Owner, Ct);

        var run = await mirror.ReconcileAsync(ChangeContext.Hub, Ct);

        var w5 = await h.Graph.NodeAsync(T("WK-5"), Ct);
        var p1 = await h.Graph.NodeAsync(T("DEMO-1"), Ct);
        Assert.Equal((h.Work, "WK-5"), (w5!.OrgId, w5.Label));
        Assert.Equal((h.Personal, "DEMO-1"), (p1!.OrgId, p1.Label));
        Assert.Equal([("DEMO-1", EdgeKinds.Blocks, "WK-5", h.Work)], await MirroredAsync(h));
        Assert.Equal(1, run.CrossOrg);
        // the personal scope sees neither the edge nor the work node
        var personal = await h.Graph.WalkAsync(new WalkQuery(T("DEMO-1"), 2, null, [h.Personal], 1000), Ct);
        Assert.Empty(personal.Nodes);
        Assert.Equal(0, (await h.Graph.EdgesAmongAsync([p1.Id, w5.Id], null, [h.Personal], [], 4000, Ct)).Total);
        var both = await h.Graph.WalkAsync(new WalkQuery(T("DEMO-1"), 2, null, [h.Personal, h.Work], 1000), Ct);
        Assert.Equal(["WK-5"], both.Nodes.Select(n => n.Node.Ref.Key));
        // a work-only scope: the edge's far end is personal, so it is neither listed nor counted
        var workOnly = await h.Graph.NodeEdgesAsync(T("WK-5"), [h.Work], null, 100, Ct);
        Assert.Equal((0, 0), (workOnly.Edges.Count, workOnly.Total));
        Assert.Empty(workOnly.ByKind);
        var all = await h.Graph.NodeEdgesAsync(T("WK-5"), [h.Personal, h.Work], null, 100, Ct);
        Assert.Equal((1, 1), (all.Edges.Count, all.Total));
        Assert.Equal(1, all.ByKind[EdgeKinds.Blocks]);
    }

    [Fact]
    public async Task Mirror_UnconfirmedProject_Mirrored()
    {
        var (h, mirror) = await CreateAsync();
        await using var _ = h;
        var agent = new ChangeContext("s1", null, null, "codex", null);
        var project = await h.Ubt.AddProjectAsync(new NewProject("Personal", DataClass.Personal, "AG", "by an agent"),
            agent, Ct);
        Assert.False(project.Confirmed);
        await h.Ubt.CreateTaskAsync(new NewTask("AG", "ag 1"), agent, Ct);
        await h.Ubt.CreateTaskAsync(new NewTask("AG", "ag 2"), agent, Ct);
        await h.Ubt.AddLinkAsync(new TaskRef("AG-1"), new TaskRef("AG-2"), LinkTypes.Blocks, agent, Ct);

        await mirror.ReconcileAsync(ChangeContext.Hub, Ct);

        var edge = Assert.Single((await h.Graph.NodeEdgesAsync(T("AG-1"), [h.Personal], null, 10, Ct)).Edges);
        Assert.Equal(("AG-2", EdgeKinds.Blocks, "ubt:AG"), (edge.Other.Ref.Key, edge.Edge.Kind, edge.Edge.SourcePath));
    }

    [Fact]
    public async Task Mirror_VanishedProject_SlotEmptied()
    {
        var (h, mirror) = await CreateAsync();
        await using var _ = h;
        await h.Ubt.AddLinkAsync(new TaskRef("DEMO-1"), new TaskRef("DEMO-2"), LinkTypes.Blocks, ChangeContext.Owner, Ct);
        // a slot of a project the hub no longer lists
        await h.Graph.ReplaceEdgesAsync(h.Personal, TaskLinkMirror.Origin, TaskLinkMirror.SourceOf("GONE"),
            [new EdgeDraft(T("GONE-1"), EdgeKinds.Blocks, T("GONE-2"))], ChangeContext.Hub, Ct);

        var run = await mirror.ReconcileAsync(ChangeContext.Hub, Ct);

        Assert.Equal((1, 1), (run.SlotsEmptied, run.Removed));
        Assert.Equal([new ParsedSlot(TaskLinkMirror.Origin, "ubt:DEMO", 1)],
            await h.Graph.ParsedSourcesOfAsync([TaskLinkMirror.Origin], Ct));
    }

    [Fact]
    public async Task Mirror_SourcePathNotAFile_NeverDroppedAsVanished()
    {
        var (h, mirror) = await CreateAsync();
        await using var _ = h;
        await h.Ubt.AddLinkAsync(new TaskRef("DEMO-1"), new TaskRef("DEMO-2"), LinkTypes.Blocks, ChangeContext.Owner, Ct);
        await mirror.ReconcileAsync(ChangeContext.Hub, Ct);
        // positive control: the slot exists
        Assert.Single(await h.Graph.ParsedSourcesOfAsync([TaskLinkMirror.Origin], Ct));

        foreach (var dir in new[] { "C:/", "C:/Users", "/", "/home", "ubt:", "ubt" })
        {
            Assert.DoesNotContain(await h.Graph.ParsedSourcesAsync(dir, Ct), s => s.Origin == TaskLinkMirror.Origin);
            Assert.DoesNotContain((await h.Graph.SlotStampsAsync(dir, Ct))?.Keys ?? [],
                k => k.StartsWith(TaskLinkMirror.Origin, StringComparison.Ordinal));
        }
    }
}
