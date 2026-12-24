using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Ubt.Domain;
using Microsoft.Data.Sqlite;

namespace AgentsHub.Graph.Tests;

public class GraphStoreTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly ChangeContext Hub = ChangeContext.Hub;

    private static NodeRef Fact(int n)
    {
        return new NodeRef(NodeKinds.Fact, $"F-{n}");
    }

    private static NodeRef File(string p)
    {
        return new NodeRef(NodeKinds.File, p);
    }

    private static EdgeDraft Cites(int fact, string path)
    {
        return new EdgeDraft(Fact(fact), EdgeKinds.Cites, File(path));
    }

    [Fact]
    public async Task Upsert_CreatesOnce_UpdatesLabel()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var first = await h.Graph.UpsertNodesAsync(h.Personal,
            [new NodeDraft(Fact(1), "one"), new NodeDraft(File("/a.cs"), "a")], Hub, None);
        var rows = (await h.Db.LogAsync()).Count;
        var again = await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(Fact(1), "one")], Hub, None);
        Assert.Equal(first[0], again[0]);
        Assert.Equal(rows, (await h.Db.LogAsync()).Count); // an unchanged upsert writes nothing
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(Fact(1), "renamed")], Hub, None);
        Assert.Equal("renamed", (await h.Graph.NodeAsync(Fact(1), None))!.Label);
        Assert.Equal(2, await h.Db.ScalarAsync("SELECT count(*) FROM graph_Node"));
    }

    [Fact]
    public async Task Upsert_UnknownKindOrOrg_Refused()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(new NodeRef("widget", "x"), "x")], Hub, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(new NodeRef(NodeKinds.File, " "), "x")], Hub, None));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Graph.UpsertNodesAsync(999, [new NodeDraft(Fact(1), "x")], Hub, None));
    }

    [Fact]
    public async Task Upsert_WorkNodeStaysWork()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Work, [new NodeDraft(File("/vpn.md"), "vpn")], Hub, None);
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(File("/vpn.md"), "vpn")], Hub, None);
        Assert.Equal(h.Work, (await h.Graph.NodeAsync(File("/vpn.md"), None))!.OrgId);
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(File("/home.md"), "home")], Hub, None);
        await h.Graph.UpsertNodesAsync(h.Work, [new NodeDraft(File("/home.md"), "home")], Hub, None);
        Assert.Equal(h.Work, (await h.Graph.NodeAsync(File("/home.md"), None))!.OrgId);
    }

    [Fact]
    public async Task Place_LowersAWorkCreatedNode_OnlyItsOwnOriginsEdgesFollow_RaisesAsAnUpsertDoes()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var task = new NodeRef(NodeKinds.Task, "T-1");
        var other = new NodeRef(NodeKinds.Task, "T-2");
        // a work source creates the node first, under a name of its own, and cites it
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:paths", "/work.md",
            [new EdgeDraft(Fact(1), EdgeKinds.Cites, task)], Hub, None, [new NodeDraft(task, "work name")]);
        await h.Graph.ReplaceEdgesAsync(h.Personal, TaskLinkMirror.Origin, "ubt:T",
            [new EdgeDraft(other, EdgeKinds.Holds, task)], Hub, None);
        Assert.Equal(h.Work,
            (await h.Graph.NodeEdgesAsync(other, [h.Personal, h.Work], null, 10, None)).Edges.Single().Edge.OrgId);

        Assert.Equal(1, await h.Graph.PlaceNodesAsync(h.Personal, [task, other], TaskLinkMirror.Origin, Hub, None));

        var node = (await h.Graph.NodeAsync(task, None))!;
        Assert.Equal((h.Personal, "T-1"), (node.OrgId, node.Label));
        var edges =
            (await h.Graph.NodeEdgesAsync(task, [h.Personal, h.Work], null, 10, None)).Edges.ToDictionary(
                e => e.Edge.Kind, e => e.Edge.OrgId);
        Assert.Equal(h.Personal, edges[EdgeKinds.Holds]);
        Assert.Equal(h.Work, edges[EdgeKinds.Cites]); // another origin's edge keeps its class
        // placed again: nothing to write
        var rows = (await h.Db.LogAsync()).Count;
        Assert.Equal(0, await h.Graph.PlaceNodesAsync(h.Personal, [task, other], TaskLinkMirror.Origin, Hub, None));
        Assert.Equal(rows, (await h.Db.LogAsync()).Count);
        // a raise takes every live edge with it
        Assert.Equal(1, await h.Graph.PlaceNodesAsync(h.Work, [other], TaskLinkMirror.Origin, Hub, None));
        Assert.Equal(h.Work,
            (await h.Graph.NodeEdgesAsync(other, [h.Personal, h.Work], null, 10, None)).Edges.Single().Edge.OrgId);
    }

    // another origin placing nodes: its edges are not classed again by their ends alone, or a work slot's edge turns
    // personal
    [Fact]
    public async Task Place_AnyOriginButTheMirrors_ArgumentException()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var task = new NodeRef(NodeKinds.Task, "T-1");
        foreach (var origin in new[] { "parser:atlas", "agent" })
            await Assert.ThrowsAsync<ArgumentException>(() =>
                h.Graph.PlaceNodesAsync(h.Personal, [task], origin, Hub, None));
        Assert.Equal(0, await h.Db.ScalarAsync("SELECT count(*) FROM graph_Node"));
        await h.Graph.PlaceNodesAsync(h.Personal, [task], TaskLinkMirror.Origin, Hub, None);
        Assert.Equal(1,
            await h.Db.ScalarAsync(
                "SELECT count(*) FROM graph_Node")); // positive control: the mirror's origin places it
    }

    [Fact]
    public async Task Place_AWorkFlaggedNodeLowered_NoLongerUnresolved()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var (task, work) = (new NodeRef(NodeKinds.Task, "T-1"), new NodeRef(NodeKinds.Task, "W-1"));
        // a work source creates both and flags them unresolved; only T-1's task is personal
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:work", "/work.md",
            [new EdgeDraft(Fact(1), EdgeKinds.Cites, task), new EdgeDraft(Fact(1), EdgeKinds.Cites, work)],
            Hub, None, [new NodeDraft(task, "T-1", true), new NodeDraft(work, "W-1", true)]);

        await h.Graph.PlaceNodesAsync(h.Personal, [task], TaskLinkMirror.Origin, Hub, None);
        await h.Graph.PlaceNodesAsync(h.Work, [work], TaskLinkMirror.Origin, Hub, None);

        var lowered = (await h.Graph.NodeAsync(task, None))!;
        Assert.Equal((h.Personal, false), (lowered.OrgId, lowered.IsUnresolved));
        Assert.True((await h.Graph.NodeAsync(work, None))!
            .IsUnresolved); // positive control: a node that stays work keeps the flag
    }

    // a label and flag one work organisation's source set must not move to an organisation another scope sees
    [Fact]
    public async Task Place_MovedBetweenTwoWorkOrganisationsOrRaised_LabelAndFlagReset()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var beta = await h.Ubt.CreateOrgAsync("Beta", DataClass.Work, ChangeContext.Owner, None);
        var (task, raised, kept) = (new NodeRef(NodeKinds.Task, "T-1"), new NodeRef(NodeKinds.Task, "T-2"),
            new NodeRef(NodeKinds.Task, "T-3"));
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:work", "/work.md",
            [new EdgeDraft(Fact(1), EdgeKinds.Cites, task), new EdgeDraft(Fact(1), EdgeKinds.Cites, kept)],
            Hub, None, [new NodeDraft(task, "acme name", true), new NodeDraft(kept, "acme name", true)]);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:home", "/home.md",
            [new EdgeDraft(Fact(2), EdgeKinds.Cites, raised)], Hub, None, [new NodeDraft(raised, "home name", true)]);

        Assert.Equal(2, await h.Graph.PlaceNodesAsync(beta, [task, raised], TaskLinkMirror.Origin, Hub, None));
        Assert.Equal(0, await h.Graph.PlaceNodesAsync(h.Work, [kept], TaskLinkMirror.Origin, Hub, None));

        foreach (var (node, org) in new[] { (task, beta), (raised, beta) })
        {
            var placed = (await h.Graph.NodeAsync(node, None))!;
            Assert.Equal((org, node.Key, false), (placed.OrgId, placed.Label, placed.IsUnresolved));
        }

        var stays = (await h.Graph.NodeAsync(kept, None))!;
        Assert.Equal((h.Work, "acme name", true),
            (stays.OrgId, stays.Label, stays.IsUnresolved)); // positive control: not moved, kept
    }

    [Fact]
    public async Task
        Place_AWorkSourcesEdgeBetweenTwoPlacedNodes_StaysWork_OwnRemovedEdgesAndAgentLinks_ClassedByTheirEnds()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var (a, b, c) = (new NodeRef(NodeKinds.Task, "T-1"), new NodeRef(NodeKinds.Task, "T-2"),
            new NodeRef(NodeKinds.Task, "T-3"));
        // a work source links two tasks it creates: its edge is work-class by its source, whatever its ends become
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:work", "/work.md", [new EdgeDraft(a, EdgeKinds.Relates, b)],
            Hub, None);
        // the placing origin's edge, removed while its end was work; an agent's link while its end was work
        await h.Graph.ReplaceEdgesAsync(h.Personal, TaskLinkMirror.Origin, "ubt:T",
            [new EdgeDraft(a, EdgeKinds.Holds, c)], Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, TaskLinkMirror.Origin, "ubt:T", [], Hub, None);
        await h.Graph.LinkAsync(b, EdgeKinds.Relates, c, Hub, None);
        const string orgOf = "SELECT OrgId FROM graph_Edge WHERE Origin = ";
        Assert.Equal((h.Work, h.Work, h.Work), (await h.Db.ScalarAsync(orgOf + "'parser:work'"),
            await h.Db.ScalarAsync(orgOf + "'parser:task-links'"),
            await h.Db.ScalarAsync(orgOf + "'agent'")));

        Assert.Equal(2, await h.Graph.PlaceNodesAsync(h.Personal, [a, b, c], TaskLinkMirror.Origin, Hub, None));

        Assert.Equal(h.Work, await h.Db.ScalarAsync(orgOf + "'parser:work'"));
        Assert.Equal((h.Personal, h.Personal),
            (await h.Db.ScalarAsync(orgOf + "'parser:task-links'"), await h.Db.ScalarAsync(orgOf + "'agent'")));
    }

    [Fact]
    public async Task Place_ANodeOfAnotherKind_ArgumentException()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => h.Graph.PlaceNodesAsync(h.Personal,
            [new NodeRef(NodeKinds.Task, "T-1"), File("/work/a.cs")], TaskLinkMirror.Origin, Hub, None));
        Assert.Equal(0, await h.Db.ScalarAsync("SELECT count(*) FROM graph_Node"));
    }

    [Fact]
    public async Task ReplaceEdges_AWorkWritersOpinion_NeverSetOnANodeThatIsNotWork()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var task = new NodeRef(NodeKinds.Task, "T-1");
        var work = new NodeRef(NodeKinds.Task, "W-1");
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(task, "mine")], Hub, None);
        await h.Graph.UpsertNodesAsync(h.Work, [new NodeDraft(work, "theirs")], Hub, None);

        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:work", "/work.md",
            [new EdgeDraft(Fact(1), EdgeKinds.Cites, task), new EdgeDraft(Fact(1), EdgeKinds.Cites, work)], Hub, None,
            [new NodeDraft(task, "work name", true), new NodeDraft(work, "work name", true)]);

        var personal = (await h.Graph.NodeAsync(task, None))!;
        Assert.Equal((h.Personal, "mine", false), (personal.OrgId, personal.Label, personal.IsUnresolved));
        var control = (await h.Graph.NodeAsync(work, None))!; // positive control: the work node takes the opinion
        Assert.Equal(("work name", true), (control.Label, control.IsUnresolved));
        // a personal writer's opinion is still written
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:mine", "/mine.md",
            [new EdgeDraft(Fact(2), EdgeKinds.Cites, task)], Hub, None, [new NodeDraft(task, "renamed")]);
        Assert.Equal("renamed", (await h.Graph.NodeAsync(task, None))!.Label);
    }

    [Fact]
    public async Task ReplaceEdges_AddsRemovesKeeps()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var first = await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/card.md",
            [Cites(1, "/a.cs"), Cites(1, "/b.cs"), Cites(1, "/a.cs")], Hub, None);
        Assert.Equal(new EdgeDiff(2, 0, 0), first);
        var second = await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/card.md",
            [Cites(1, "/b.cs"), Cites(2, "/c.cs")], Hub, None);
        Assert.Equal(new EdgeDiff(1, 1, 1), second);
        var rows = (await h.Db.LogAsync()).Count;
        Assert.Equal(new EdgeDiff(0, 0, 2),
            await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/card.md",
                [Cites(1, "/b.cs"), Cites(2, "/c.cs")], Hub, None));
        Assert.Equal(rows, (await h.Db.LogAsync()).Count);
        Assert.Equal(2, await h.Db.ScalarAsync("SELECT count(*) FROM graph_Edge WHERE IsRemoved = 0"));
        Assert.Equal(3, await h.Db.ScalarAsync("SELECT count(*) FROM graph_Edge")); // the removed one is a tombstone
    }

    [Fact]
    public async Task ReplaceEdges_OtherSourceUntouched()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/one.md", [Cites(1, "/a.cs")], Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/two.md", [Cites(1, "/a.cs")], Hub,
            None); // one fact in two cards: two edges
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:commits", "/one.md", [Cites(1, "/a.cs")], Hub, None);
        Assert.Equal(new EdgeDiff(0, 1, 0),
            await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/one.md", [], Hub, None));
        Assert.Equal(2, await h.Db.ScalarAsync("SELECT count(*) FROM graph_Edge WHERE IsRemoved = 0"));
    }

    [Fact]
    public async Task ReplaceEdges_NewEdgeRemembersTheTargetsFingerprint_KeptEdgeKeepsItsOwn()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(File("/a.cs"), "a")], Hub, None);
        await h.Graph.SetFingerprintAsync(File("/a.cs"), "v1", Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/card.md", [Cites(1, "/a.cs")], Hub, None);
        await h.Graph.SetFingerprintAsync(File("/a.cs"), "v2", Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/card.md", [Cites(1, "/a.cs")], Hub, None);
        Assert.Equal(1, await h.Db.ScalarAsync("SELECT count(*) FROM graph_Edge WHERE IsRemoved = 0"));
        Assert.Equal(1,
            await h.Db.ScalarAsync("SELECT count(*) FROM graph_Edge WHERE IsRemoved = 0 AND FingerprintSeen = 'v1'"));
        Assert.Equal(1, await h.Db.ScalarAsync("SELECT count(*) FROM graph_Edge")); // kept, not removed and added again
    }

    [Fact]
    public async Task ReplaceEdges_BadOriginKindOrConfidence_Refused()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.ReplaceEdgesAsync(h.Personal, "agent", "/x.md", [], Hub, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.ReplaceEdgesAsync(h.Personal, "parser:", "/x.md", [], Hub, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.ReplaceEdgesAsync(h.Personal, "parser:p", "", [], Hub, None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.ReplaceEdgesAsync(h.Personal, "parser:p", "/x.md",
            [new EdgeDraft(Fact(1), "likes", File("/a"))], Hub, None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.ReplaceEdgesAsync(h.Personal, "parser:p", "/x.md",
            [new EdgeDraft(Fact(1), EdgeKinds.Cites, File("/a"), 1.5)], Hub, None));
    }

    [Fact]
    public async Task Fingerprint_ChangedReturnsTrue_SameReturnsFalse()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(File("/a.cs"), "a")], Hub, None);
        Assert.True(await h.Graph.SetFingerprintAsync(File("/a.cs"), "abc", Hub, None));
        Assert.False(await h.Graph.SetFingerprintAsync(File("/a.cs"), "abc", Hub, None));
        Assert.True(await h.Graph.SetFingerprintAsync(File("/a.cs"), null, Hub, None)); // gone is a change
        Assert.Null((await h.Graph.NodeAsync(File("/a.cs"), None))!.Fingerprint);
        await Assert.ThrowsAsync<NotFoundException>(() => h.Graph.SetFingerprintAsync(File("/none"), "x", Hub, None));
    }

    [Fact]
    public async Task Link_Agent_Idempotent()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal,
            [new NodeDraft(Fact(1), "f"), new NodeDraft(new NodeRef(NodeKinds.Task, "DEMO-1"), "t")], Hub, None);
        var a = await h.Graph.LinkAsync(Fact(1), EdgeKinds.Relates, new NodeRef(NodeKinds.Task, "DEMO-1"), Hub, None);
        var rows = (await h.Db.LogAsync()).Count;
        Assert.Equal(a,
            await h.Graph.LinkAsync(Fact(1), EdgeKinds.Relates, new NodeRef(NodeKinds.Task, "DEMO-1"), Hub, None));
        Assert.Equal(rows, (await h.Db.LogAsync()).Count);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Graph.LinkAsync(Fact(1), EdgeKinds.Relates, Fact(9), Hub, None));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.LinkAsync(Fact(1), "likes", Fact(1), Hub, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Graph.LinkAsync(Fact(1), EdgeKinds.Cites, new NodeRef(NodeKinds.Task, "DEMO-1"), Hub, None));
    }

    [Fact]
    public async Task Unlink_Tombstones()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(Fact(1), "f"), new NodeDraft(Fact(2), "g")], Hub,
            None);
        var id = await h.Graph.LinkAsync(Fact(1), EdgeKinds.Relates, Fact(2), Hub, None);
        await h.Graph.UnlinkAsync(id, Hub, None);
        await h.Graph.UnlinkAsync(id, Hub, None);
        Assert.Equal(1, await h.Db.ScalarAsync("SELECT IsRemoved FROM graph_Edge WHERE Id = $id", ("$id", id)));
        Assert.Empty(await h.Graph.NeighborsAsync(Fact(1), 1, null, 10, None));
        Assert.NotEqual(id,
            await h.Graph.LinkAsync(Fact(1), EdgeKinds.Relates, Fact(2), Hub, None)); // a new link after an unlink
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/c.md", [Cites(1, "/a.cs")], Hub, None);
        var parsed = await h.Db.ScalarAsync("SELECT Id FROM graph_Edge WHERE Origin = 'parser:paths'");
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.UnlinkAsync(parsed, Hub, None));
        await Assert.ThrowsAsync<NotFoundException>(() => h.Graph.UnlinkAsync(999, Hub, None));
    }

    [Fact]
    public async Task WorkEnd_EdgeIsWorkClass()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Work, [new NodeDraft(File("/work.cs"), "w")], Hub, None);
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(Fact(1), "f")], Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/c.md", [Cites(1, "/work.cs")], Hub, None);
        Assert.Equal(h.Work, await h.Db.ScalarAsync("SELECT OrgId FROM graph_Edge"));
        await h.Graph.LinkAsync(File("/work.cs"), EdgeKinds.Relates, Fact(1), Hub, None);
        Assert.Equal(h.Work, await h.Db.ScalarAsync("SELECT OrgId FROM graph_Edge WHERE Origin = 'agent'"));
    }

    [Fact]
    public async Task NodeBecomesWork_ItsEdgesBecomeWork()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/card1.md", [Cites(1, "/a.cs")], Hub, None);
        Assert.Equal(h.Personal, await h.Db.ScalarAsync("SELECT OrgId FROM graph_Edge"));
        await h.Graph.UpsertNodesAsync(h.Work, [new NodeDraft(File("/a.cs"), "a")], Hub, None);
        Assert.Equal(h.Work, await h.Db.ScalarAsync("SELECT OrgId FROM graph_Edge"));
    }

    [Fact]
    public async Task ReplaceEdges_FromAWorkSource_IsWork_ButLeavesSharedNodesAlone()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(File("/shared.md"), "Shared notes")], Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Work, "parser:paths", "/work-card.md", [Cites(9, "/shared.md")], Hub, None);
        var shared = (await h.Graph.NodeAsync(File("/shared.md"), None))!;
        Assert.Equal((h.Personal, "Shared notes"),
            (shared.OrgId, shared.Label)); // the derived row is the edge, not the shared node
        Assert.Equal(h.Work, await h.Db.ScalarAsync("SELECT OrgId FROM graph_Edge"));
        Assert.Equal(h.Work, (await h.Graph.NodeAsync(Fact(9), None))!.OrgId); // created by the work source
    }

    [Fact]
    public async Task Upsert_KeyAsLabelOrNullFlag_ChangesNothing()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var slug = new NodeRef(NodeKinds.CardRef, "no-such");
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(slug, "No such card", true)], Hub, None);
        var rows = (await h.Db.LogAsync()).Count;
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(slug, "no-such")], Hub, None);
        var node = (await h.Graph.NodeAsync(slug, None))!;
        Assert.Equal(("No such card", true), (node.Label, node.IsUnresolved));
        Assert.Equal(rows, (await h.Db.LogAsync()).Count);
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(slug, "no-such", false)], Hub, None);
        Assert.False((await h.Graph.NodeAsync(slug, None))!.IsUnresolved);
    }

    [Fact]
    public async Task ReAddedEdge_StartsFromItsTombstonesBaseline()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(File("/a.cs"), "a")], Hub, None);
        await h.Graph.SetFingerprintAsync(File("/a.cs"), "v1", Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/c.md", [Cites(1, "/a.cs")], Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/c.md", [], Hub, None);
        await h.Graph.SetFingerprintAsync(File("/a.cs"), "v2", Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/c.md", [Cites(1, "/a.cs")], Hub, None);
        Assert.Equal("v1",
            (await h.Graph.EdgesToAsync([File("/a.cs")], EdgeKinds.Cites, None)).Single().FingerprintSeen);
    }

    [Fact]
    public async Task EdgesTo_And_RecordSeen()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/c.md",
            [Cites(1, "/a.cs"), Cites(2, "/a.cs"), Cites(3, "/b.cs")], Hub, None);
        var edges = await h.Graph.EdgesToAsync([File("/a.cs"), File("/none")], EdgeKinds.Cites, None);
        Assert.Equal(["F-1", "F-2"], edges.Select(e => e.From.Ref.Key));
        Assert.All(edges,
            e => Assert.Null(e.FingerprintSeen)); // the target had no fingerprint yet: a first sighting comes later
        await h.Graph.SetFingerprintAsync(File("/a.cs"), "v1", Hub, None);
        var drifted =
            await h.Graph.DriftedEdgesAsync(EdgeKinds.Cites,
                None); // first sightings of /a.cs; /b.cs has no fingerprint
        Assert.Equal(["F-1", "F-2"], drifted.Select(e => e.From.Ref.Key));
        Assert.Equal(2, await h.Graph.RecordSeenAsync(drifted, Hub, None));
        Assert.Equal(0,
            await h.Graph.RecordSeenAsync(drifted, Hub, None)); // already recorded: the edges changed since that read
        Assert.Empty(await h.Graph.DriftedEdgesAsync(EdgeKinds.Cites, None));
        await h.Graph.SetFingerprintAsync(File("/a.cs"), null, Hub, None); // gone: drifted, then seen gone
        var gone = await h.Graph.DriftedEdgesAsync(EdgeKinds.Cites, None);
        Assert.Equal(2, await h.Graph.RecordSeenAsync(gone, Hub, None));
        Assert.All(await h.Graph.EdgesToAsync([File("/a.cs")], EdgeKinds.Cites, None),
            e => Assert.Equal(Fingerprints.SeenGone, e.FingerprintSeen));
        Assert.Empty(await h.Graph.DriftedEdgesAsync(EdgeKinds.Cites, None));
        await h.Graph.SetFingerprintAsync(File("/a.cs"), "v1", Hub, None); // back: a change against "seen gone"
        Assert.Equal(2, (await h.Graph.DriftedEdgesAsync(EdgeKinds.Cites, None)).Count);
        Assert.Equal(2,
            await h.Graph.RecordSeenAsync(await h.Graph.DriftedEdgesAsync(EdgeKinds.Cites, None), Hub, None));
        Assert.All(await h.Graph.EdgesToAsync([File("/a.cs")], EdgeKinds.Cites, None),
            e => Assert.Equal("v1", e.FingerprintSeen));
        Assert.Empty(await h.Graph.EdgesToAsync([File("/a.cs")], EdgeKinds.LinksTo, None));
    }

    [Fact]
    public async Task AgentLink_UniqueInTheDatabaseToo()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(Fact(1), "f"), new NodeDraft(Fact(2), "g")], Hub,
            None);
        await h.Graph.LinkAsync(Fact(1), EdgeKinds.Relates, Fact(2), Hub, None);
        await using var conn = HubDb.Open(h.Db.Options, false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "INSERT INTO graph_Edge (OrgId, FromId, ToId, Kind, Origin, SourcePath, Confidence, IsRemoved, Revision) "
            + "SELECT OrgId, FromId, ToId, Kind, Origin, NULL, 1, 0, 1 FROM graph_Edge";
        await Assert.ThrowsAsync<SqliteException>(() =>
            cmd.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task EveryWrite_Logged_NothingDeleted()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var start = (await h.Db.LogAsync()).Count;
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/c.md", [Cites(1, "/a.cs")], Hub, None);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:paths", "/c.md", [], Hub, None);
        var rows = (await h.Db.LogAsync()).Skip(start).Select(r => (r.Entity, r.Op)).ToList();
        Assert.Equal(
            [("graph-node", "create"), ("graph-node", "create"), ("graph-edge", "create"), ("graph-edge", "update")],
            rows);
    }
}
