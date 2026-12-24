using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Graph.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph.Tests;

/// <summary>
///     Node and edge attributes per parsed slot: replaced with the slot, an unchanged write logs nothing, a change updates
///     one row, a moved line is no change of the edge.
/// </summary>
public sealed class NodeAttrTests
{
    private const string Origin = "parser:attr-test";
    private const string Slot = "C:/attrs/Model.cs";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NodeRef T(string key)
    {
        return new NodeRef(NodeKinds.Table, key);
    }

    private static EdgeDraft Ref(string from, string to, int? line = null, string? attrs = null)
    {
        return new EdgeDraft(T(from), EdgeKinds.References, T(to), 1, line, attrs);
    }

    private static Task<EdgeDiff> Write(GraphTestHost h, IReadOnlyList<EdgeDraft> edges,
        IReadOnlyList<NodeAttrDraft>? attrs, string origin = Origin,
        string slot = Slot, long? org = null)
    {
        return h.Graph.ReplaceEdgesAsync(org ?? h.Personal, origin, slot, edges, null, attrs, ChangeContext.Owner, Ct);
    }

    private static Task<List<GraphNodeAttr>> Attrs(GraphTestHost h, bool liveOnly = true)
    {
        return h.Db.Reader.ReadAsync<GraphDbContext, List<GraphNodeAttr>>((db, c) =>
            db.NodeAttrs.AsNoTracking().Where(a => !liveOnly || !a.IsRemoved).OrderBy(a => a.Id).ToListAsync(c), Ct);
    }

    private static Task<List<GraphEdge>> Edges(GraphTestHost h)
    {
        return h.Db.Reader.ReadAsync<GraphDbContext, List<GraphEdge>>(
            (db, c) => db.Edges.AsNoTracking().Where(e => !e.IsRemoved).OrderBy(e => e.Id).ToListAsync(c), Ct);
    }

    /// <summary>The change-log rows written since <paramref name="seen" /> rows, as (entity, op, entity id).</summary>
    private static async Task<List<(string Entity, string Op, long Id)>> LogSince(GraphTestHost h, int seen)
    {
        return [.. (await h.Db.LogAsync()).Skip(seen).Select(r => (r.Entity, r.Op, r.EntityId))];
    }

    private static async Task<int> LogCount(GraphTestHost h)
    {
        return (await h.Db.LogAsync()).Count;
    }

    [Fact]
    public async Task Replace_AttrsWritten_ReadBack()
    {
        await using var h = await GraphTestHost.CreateAsync();

        var diff = await Write(h, [Ref("ord_Order", "ord_Customer", 14)],
        [
            new NodeAttrDraft(T("ord_Order"),
                """{ "module": "Core", "columns": [ { "name": "Id", "type": "long", "key": true } ] }""", 12)
        ]);

        var order = (await h.Graph.NodeAsync(T("ord_Order"), Ct))!;
        var row = Assert.Single(await Attrs(h));
        Assert.Equal(new EdgeDiff(1, 0, 0), diff);
        Assert.Equal((order.Id, Origin, Slot, 12, h.Personal),
            (row.NodeId, row.Origin, row.SourcePath, row.Line, row.OrgId));
        // canonical: keys in ordinal order at every depth, no whitespace, the array in its own order
        Assert.Equal("""{"columns":[{"key":true,"name":"Id","type":"long"}],"module":"Core"}""", row.Json);
        Assert.Equal(14, Assert.Single(await Edges(h)).Line);
    }

    [Fact]
    public async Task Replace_AttributedNodeWithoutAnEdge_IsCreated_InTheSlotsOrganisation()
    {
        await using var h = await GraphTestHost.CreateAsync();

        await Write(h, [], [new NodeAttrDraft(T("ord_Lonely"), """{"module":"Core"}""")], org: h.Work);

        var node = (await h.Graph.NodeAsync(T("ord_Lonely"), Ct))!;
        var row = Assert.Single(await Attrs(h));
        Assert.Equal((h.Work, node.Id, h.Work, (int?)null), (node.OrgId, row.NodeId, row.OrgId, row.Line));
    }

    [Fact]
    public async Task Replace_SameAttrs_WritesNothing()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, [Ref("a", "b", 3, """{"soft":false,"refs":[1,2]}""")],
            [new NodeAttrDraft(T("a"), """{"module":"Core","rows":10}""", 5), new NodeAttrDraft(T("b"), "{}")]);
        var seen = await LogCount(h);

        // the same attributes spelled another way: other key order, other whitespace
        var again = await Write(h, [Ref("a", "b", 3, """{ "refs": [1, 2], "soft": false }""")],
            [new NodeAttrDraft(T("b"), " { } "), new NodeAttrDraft(T("a"), """{ "rows": 10, "module": "Core" }""", 5)]);

        Assert.Empty(await LogSince(h, seen)); // no new change-log Seq
        Assert.Equal(new EdgeDiff(0, 0, 1), again);
        Assert.Equal(2, (await Attrs(h)).Count);
    }

    [Fact]
    public async Task Replace_AVolatileKeyAlone_WritesNothing()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, [],
        [
            new NodeAttrDraft(T("a"),
                """{"state":"observed","observedAt":"2026-10-09T10:00:00Z","access":{"observedAt":"x","hub":"M"}}""")
        ]);
        var seen = await LogCount(h);

        await Write(h, [],
        [
            new NodeAttrDraft(T("a"),
                """{"state":"observed","observedAt":"2026-10-10T11:00:00Z","access":{"observedAt":"y","hub":"M"}}""")
        ]);

        Assert.Empty(await LogSince(h, seen));
        Assert.Equal("""{"access":{"hub":"M"},"state":"observed"}""", Assert.Single(await Attrs(h)).Json);
    }

    [Fact]
    public async Task Replace_AttrChanged_OneRow_Logged()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, [Ref("a", "b")],
            [new NodeAttrDraft(T("a"), """{"rows":10}""", 5), new NodeAttrDraft(T("b"), """{"rows":2}""", 9)]);
        var before = await Attrs(h);
        var seen = await LogCount(h);

        var diff = await Write(h, [Ref("a", "b")],
            [new NodeAttrDraft(T("a"), """{"rows":11}""", 5), new NodeAttrDraft(T("b"), """{"rows":2}""", 9)]);

        var after = await Attrs(h);
        Assert.Equal([("graph-node-attr", "update", before[0].Id)], await LogSince(h, seen));
        Assert.Equal(new EdgeDiff(0, 0, 1), diff); // a node's attributes are no change of an edge
        Assert.Equal(1, diff.NodeAttrsChanged); // ... they are a change of the slot (a refresh that wrote)
        Assert.Equal([(before[0].Id, """{"rows":11}"""), (before[1].Id, """{"rows":2}""")],
            after.Select(a => (a.Id, a.Json)));
        Assert.Equal((before[1].Revision, true), (after[1].Revision, after[0].Revision > before[0].Revision));

        // a line that moved is one in-place update of that row too
        seen = await LogCount(h);
        var moved = await Write(h, [Ref("a", "b")],
            [new NodeAttrDraft(T("a"), """{"rows":11}""", 5), new NodeAttrDraft(T("b"), """{"rows":2}""", 10)]);
        Assert.Equal([("graph-node-attr", "update", before[1].Id)], await LogSince(h, seen));
        Assert.Equal(0, moved.NodeAttrsChanged); // a line that moved alone is not counted (D166, as an edge's line)
        Assert.Equal(10, (await Attrs(h))[1].Line);
    }

    [Fact]
    public async Task Replace_EmptyAttrList_RemovesTheSlotsAttrs()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, [Ref("a", "b")],
            [new NodeAttrDraft(T("a"), """{"rows":10}"""), new NodeAttrDraft(T("b"), """{"rows":2}""")]);
        await Write(h, [], [new NodeAttrDraft(T("a"), """{"other":"slot"}""")], slot: "C:/attrs/Other.cs");

        var diff = await Write(h, [Ref("a", "b")], []);

        var all = await Attrs(h, false);
        Assert.Equal(new EdgeDiff(0, 0, 1), diff);
        Assert.Equal([(Slot, true), (Slot, true), ("C:/attrs/Other.cs", false)],
            all.Select(a => (a.SourcePath, a.IsRemoved)));
        Assert.Single(await Edges(h)); // the slot's edges are untouched

        // an attribute that comes back is a live row again, and one alone
        await Write(h, [Ref("a", "b")], [new NodeAttrDraft(T("a"), """{"rows":10}""")]);
        Assert.Equal([Slot, "C:/attrs/Other.cs"],
            (await Attrs(h)).Select(a => a.SourcePath).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Replace_OneAttrLeftOut_RemovesThatRowOnly()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, [], [new NodeAttrDraft(T("a"), """{"rows":10}"""), new NodeAttrDraft(T("b"), """{"rows":2}""")]);
        var before = await Attrs(h);
        var seen = await LogCount(h);

        await Write(h, [], [new NodeAttrDraft(T("b"), """{"rows":2}""")]);

        Assert.Equal([("graph-node-attr", "update", before[0].Id)], await LogSince(h, seen));
        Assert.Equal(before[1].Id, Assert.Single(await Attrs(h)).Id);
    }

    [Fact]
    public async Task Replace_NullAttrs_LeavesThemAlone()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, [Ref("a", "b")], [new NodeAttrDraft(T("a"), """{"rows":10}""", 5)]);
        var before = Assert.Single(await Attrs(h));
        var seen = await LogCount(h);

        // a caller that knows nothing of attributes, in both forms: the slot's edges change, its attributes stay
        await h.Graph.ReplaceEdgesAsync(h.Personal, Origin, Slot, [Ref("a", "b")], ChangeContext.Owner, Ct);
        await Write(h, [Ref("a", "b")], null);
        Assert.Empty(await LogSince(h, seen));
        var dropped = await h.Graph.ReplaceEdgesAsync(h.Personal, Origin, Slot, [], ChangeContext.Owner, Ct);

        var after = Assert.Single(await Attrs(h));
        Assert.Equal(1, dropped.Removed);
        Assert.Equal((before.Id, before.Json, before.Line, before.Revision),
            (after.Id, after.Json, after.Line, after.Revision));
    }

    [Fact]
    public async Task ParsedSources_ListASlotOfAttrsAlone()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, [Ref("a", "b")], [new NodeAttrDraft(T("a"), """{"rows":10}""")]);
        await Write(h, [], [new NodeAttrDraft(T("a"), """{"x":1}"""), new NodeAttrDraft(T("b"), """{"x":2}""")],
            slot: "C:/attrs/Only.cs");
        await Write(h, [], [new NodeAttrDraft(T("a"), """{"lastCommitAt":"2026-10-01"}""")], slot: "git:C:/attrs");
        await Write(h, [], [new NodeAttrDraft(T("a"), """{"gone":true}""")], slot: "C:/attrs/Gone.cs");
        await Write(h, [], [], slot: "C:/attrs/Gone.cs");
        await Write(h, [], [new NodeAttrDraft(T("a"), """{"x":1}""")], "parser:other", "C:/attrs/Only.cs");

        var slots = await h.Graph.ParsedSourcesOfAsync([Origin], Ct);
        var under = await h.Graph.ParsedSourcesAsync("C:/attrs", Ct);

        Assert.Equal(
            [
                new ParsedSlot(Origin, "C:/attrs/Model.cs", 1, 1), new ParsedSlot(Origin, "C:/attrs/Only.cs", 0, 2),
                new ParsedSlot(Origin, "git:C:/attrs", 0, 1)
            ],
            slots);
        Assert.Equal(
            [
                new ParsedSource(Origin, "C:/attrs/Model.cs"), new ParsedSource(Origin, "C:/attrs/Only.cs"),
                new ParsedSource("parser:other", "C:/attrs/Only.cs")
            ],
            under);
    }

    private static ProjectOptions CafeOptions(string repo)
    {
        return new ProjectOptions(
            [repo], ["tests"], "LogEntity", "log_Change",
            "HookRun",
            "Q", "docs/spec.md", "Decisions");
    }

    [Fact]
    public async Task Refresh_KeepsAttrs()
    {
        // an Indexer full run over the Cafe fixtures, twice
        await using var h = await GraphTestHost.CreateAsync();
        var repo = TextRefScan.NormalizePath(Path.Combine(AppContext.BaseDirectory, "Fixtures", "project", "repo"))!;
        var request = new IndexRequest([new IndexRoot(repo, h.Personal)]);

        Indexer Make()
        {
            var setup = new ProjectSetup(CafeOptions(repo));
            return new Indexer(h.Graph, h.Ubt,
                [new SlnxParser(setup), new CsprojParser(setup), new EfModelParser(setup), new ProjectFileAttrs()], [],
                [], [setup]);
        }

        var first = Make();
        Assert.Empty((await first.IndexAsync(request, ChangeContext.Hub, Ct)).Errors);
        var written = await Attrs(h);
        var seen = await LogCount(h);
        Assert.True(written.Count(a => a.Origin == "parser:attr-test") >= 4, $"{written.Count} attribute rows");
        Assert.All(written.Where(a => a.Origin == "parser:attr-test"),
            a => Assert.Equal("""{"sdk":true,"v2":false}""", a.Json));
        Assert.Contains(written,
            a => a.Origin == "parser:ef-model"); // the data model's tables ride the same refresh
        Assert.Contains(await Edges(h), e => e.Attrs == """{"quiet":true}""" && e.Line >= 1);

        // a new Indexer, then the same one again: neither writes, the attributes are intact
        var second = await Make().IndexAsync(request, ChangeContext.Hub, Ct);
        var third = await first.IndexAsync(request, ChangeContext.Hub, Ct);

        Assert.Empty(second.Errors.Concat(third.Errors));
        Assert.Equal((0, 0, 0, 0), (second.EdgesAdded, second.EdgesRemoved, third.EdgesAdded, third.EdgesRemoved));
        Assert.Empty(await LogSince(h, seen));
        Assert.Equal(written.Select(a => (a.Id, a.Json, a.Revision)),
            (await Attrs(h)).Select(a => (a.Id, a.Json, a.Revision)));
    }

    [Fact]
    public async Task Refresh_AttrOrLineOnlyChange_IsWritten()
    {
        // the same Indexer over a file whose edges stay: only a line moves, then only an attribute changes - each is one row written
        await using var h = await GraphTestHost.CreateAsync();
        var root = Directory.CreateTempSubdirectory("aghub-attrs-").FullName;
        try
        {
            var file = Path.Combine(root, "A.csproj");
            File.WriteAllText(file, "<Project Sdk=\"x\" />");
            var indexer = new Indexer(h.Graph, h.Ubt, [new ProjectFileAttrs()], [], []);
            var request = new IndexRequest([new IndexRoot(root, h.Personal)]);
            await indexer.IndexAsync(request, ChangeContext.Hub, Ct);
            var (edge, attr) = (Assert.Single(await Edges(h)), Assert.Single(await Attrs(h)));
            var seen = await LogCount(h);

            File.WriteAllText(file, "\n\n<Project Sdk=\"x\" />");
            var moved = await indexer.IndexAsync(request, ChangeContext.Hub, Ct);

            Assert.Equal((0, 0, 0), (moved.Errors.Count, moved.EdgesAdded, moved.EdgesRemoved));
            Assert.Equal([("graph-edge", "update", edge.Id)], await LogSince(h, seen));
            Assert.Equal((1, 3), (edge.Line, Assert.Single(await Edges(h)).Line));

            seen = await LogCount(h);
            File.WriteAllText(file, "\n\n<Project Sdk=\"x\" v2 />");
            await indexer.IndexAsync(request, ChangeContext.Hub, Ct);

            Assert.Equal([("graph-node-attr", "update", attr.Id)], await LogSince(h, seen));
            Assert.Equal("""{"sdk":true,"v2":true}""", Assert.Single(await Attrs(h)).Json);
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    [Fact]
    public async Task Refresh_AttrRowsAnotherWriteRemoved_AreWrittenAgain_ASlotOfAttrsAloneHasAStamp()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var root = Directory.CreateTempSubdirectory("aghub-attrs-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "Only.csproj"), "<Project />"); // no Sdk: attributes, no edge
            var indexer = new Indexer(h.Graph, h.Ubt, [new ProjectFileAttrs()], [], []);
            var request = new IndexRequest([new IndexRoot(root, h.Personal)]);
            await indexer.IndexAsync(request, ChangeContext.Hub, Ct);
            var first = Assert.Single(await Attrs(h));
            var rootKey = TextRefScan.NormalizePath(root)!;
            var stamp = Assert.Single((await h.Graph.SlotStampsAsync(rootKey, Ct))!);
            Assert.Equal("parser:attr-test|" + first.SourcePath, stamp.Key);

            // unchanged: the Indexer's own write is trusted, nothing is written
            var seen = await LogCount(h);
            await indexer.IndexAsync(request, ChangeContext.Hub, Ct);
            Assert.Empty(await LogSince(h, seen));
            // another write empties the slot: its stamp is gone, so the next run writes the row again
            await Write(h, [], [], slot: first.SourcePath);
            Assert.Empty((await h.Graph.SlotStampsAsync(rootKey, Ct))!);
            await indexer.IndexAsync(request, ChangeContext.Hub, Ct);
            var again = Assert.Single(await Attrs(h));
            Assert.NotEqual(first.Id, again.Id);
            // another write rewrites the row in place: the stamp moves with its revision
            var before = Assert.Single((await h.Graph.SlotStampsAsync(rootKey, Ct))!).Value;
            await Write(h, [],
            [
                new NodeAttrDraft(new NodeRef(NodeKinds.SolutionProject, first.SourcePath),
                    """{"by":"another writer"}""")
            ], slot: first.SourcePath);
            Assert.NotEqual(before, Assert.Single((await h.Graph.SlotStampsAsync(rootKey, Ct))!).Value);
            await indexer.IndexAsync(request, ChangeContext.Hub, Ct);
            Assert.Equal("""{"sdk":true,"v2":false}""", Assert.Single(await Attrs(h)).Json);
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    [Fact]
    public async Task Refresh_AFileGone_DropsItsAttrsWithItsEdges()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var root = Directory.CreateTempSubdirectory("aghub-attrs-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "A.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
            File.WriteAllText(Path.Combine(root, "B.csproj"), "<Project />");
            var indexer = new Indexer(h.Graph, h.Ubt, [new ProjectFileAttrs()], [], []);
            var request = new IndexRequest([new IndexRoot(root, h.Personal)]);
            await indexer.IndexAsync(request, ChangeContext.Hub, Ct);
            Assert.Equal(2, (await Attrs(h)).Count);

            File.Delete(Path.Combine(root, "B.csproj"));
            var run = await indexer.IndexAsync(request, ChangeContext.Hub, Ct);

            Assert.Empty(run.Errors);
            Assert.EndsWith("/A.csproj", Assert.Single(await Attrs(h)).SourcePath, StringComparison.Ordinal);
            Assert.Single(await Edges(h));
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    [Fact]
    public async Task TwoOrigins_SameNode_AttrsKeptApart()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, [], [new NodeAttrDraft(T("a"), """{"columns":3}""")], "parser:ef-model");
        await Write(h, [], [new NodeAttrDraft(T("a"), """{"logged":true}""")], "parser:log-entities");
        await Write(h, [], [new NodeAttrDraft(T("a"), """{"columns":4}""")], "parser:ef-model", "C:/attrs/Other.cs");

        var node = (await h.Graph.NodeAsync(T("a"), Ct))!;
        var rows = await Attrs(h);
        Assert.All(rows, r => Assert.Equal(node.Id, r.NodeId));
        Assert.Equal([
            ("parser:ef-model", Slot, """{"columns":3}"""), ("parser:log-entities", Slot, """{"logged":true}"""),
            ("parser:ef-model", "C:/attrs/Other.cs", """{"columns":4}""")
        ], rows.Select(r => (r.Origin, r.SourcePath, r.Json)));

        // one origin's slot emptied: the other origin's row and the other file's row stay
        await Write(h, [], [], "parser:ef-model");

        Assert.Equal([("parser:log-entities", Slot), ("parser:ef-model", "C:/attrs/Other.cs")],
            (await Attrs(h)).Select(r => (r.Origin, r.SourcePath)));
    }

    [Fact]
    public async Task Attr_OfAWorkNode_IsWorkClass_AndFollowsItsNodeIntoWork()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Work, [new NodeDraft(T("w"), "w")], ChangeContext.Owner, Ct);
        await Write(h, [], [new NodeAttrDraft(T("w"), """{"x":1}"""), new NodeAttrDraft(T("p"), """{"x":2}""")]);
        Assert.Equal([h.Work, h.Personal], (await Attrs(h)).Select(a => a.OrgId));

        // the personal node is reached by a work organisation: its attribute rows become work-class with it
        await h.Graph.UpsertNodesAsync(h.Work, [new NodeDraft(T("p"), "p")], ChangeContext.Owner, Ct);

        Assert.Equal([h.Work, h.Work], (await Attrs(h)).Select(a => a.OrgId));
    }

    [Fact]
    public async Task TwoForeignKeys_OneEdge_BothColumns()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var parsed = new ForeignKeys().Parse(new ParseInput("C:/attrs/ord_Order.fk",
            "fk ord_Customer CustomerId\nfk ord_Item ItemId\nfk ord_Customer PayerId soft\n", h.Personal));

        var diff = await Write(h, parsed.Edges, []);

        var customer = (await h.Graph.NodeAsync(T("ord_Customer"), Ct))!;
        var edges = await Edges(h);
        Assert.Equal((new EdgeDiff(2, 0, 0), 2), (diff, edges.Count));
        var edge = Assert.Single(edges, e => e.ToId == customer.Id);
        Assert.Equal(("""{"refs":[{"column":"CustomerId","soft":false},{"column":"PayerId","soft":true}]}""", 1),
            (edge.Attrs, edge.Line));

        // the store never merges: two drafts of one edge that disagree would lose a column, so the slot is refused with its path
        var seen = await LogCount(h);
        var ex = await Assert.ThrowsAsync<RefusedException>(() => Write(h,
        [
            Ref("ord_Order", "ord_Customer", 1, """{"refs":[{"column":"CustomerId","soft":false}]}"""),
            Ref("ord_Order", "ord_Customer", 3, """{"refs":[{"column":"PayerId","soft":true}]}""")
        ], []));
        Assert.Contains(Slot, ex.Message, StringComparison.Ordinal);
        Assert.Empty(await LogSince(h, seen));
        // the same draft twice counts once, as before
        Assert.Equal(new EdgeDiff(0, 1, 1), await Write(h, [parsed.Edges[0], parsed.Edges[0] with { Line = 9 }], []));
    }

    [Fact]
    public async Task EdgeAttrsChanged_InPlace_Counted()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h,
            [Ref("a", "b", 3, """{"soft":false}"""), Ref("a", "c", 4), Ref("a", "d", 5, """{"quiet":true}""")], null);
        var before = await Edges(h);
        var seen = await LogCount(h);

        // one edge's attributes change, one gains attributes, one loses them: three in-place updates, no edge added or removed
        var diff = await Write(h,
            [Ref("a", "b", 3, """{"soft":true}"""), Ref("a", "c", 4, """{"planned":true}"""), Ref("a", "d", 5)], null);

        var after = await Edges(h);
        Assert.Equal((0, 0, 0, 3), (diff.Added, diff.Removed, diff.Unchanged, diff.AttrsChanged));
        Assert.Equal(before.Select(e => e.Id), after.Select(e => e.Id));
        Assert.Equal(["""{"soft":true}""", """{"planned":true}""", null], after.Select(e => e.Attrs));
        Assert.Equal(before.Select(e => e.FingerprintSeen), after.Select(e => e.FingerprintSeen));
        Assert.Equal(before.Select(e => ("graph-edge", "update", e.Id)), (await LogSince(h, seen)).Order());

        // the same again: nothing changes, nothing is counted
        var again = await Write(h,
            [Ref("a", "b", 3, """{ "soft": true }"""), Ref("a", "c", 4, """{"planned":true}"""), Ref("a", "d", 5)],
            null);
        Assert.Equal(new EdgeDiff(0, 0, 3), again);
    }

    [Fact]
    public async Task LineOnlyChange_UpdatedInPlace_NotChanged()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, [Ref("a", "b", 3, """{"soft":false}"""), Ref("a", "c", 10), Ref("a", "d", 20)], null);
        var before = await Edges(h);
        var seen = await LogCount(h);

        // two lines above the last two edges were added to the file: their lines move, the first edge's does not
        var diff = await Write(h, [Ref("a", "b", 3, """{"soft":false}"""), Ref("a", "c", 12), Ref("a", "d", 22)], null);

        var after = await Edges(h);
        Assert.Equal(new EdgeDiff(0, 0, 3), diff);
        Assert.Equal(0, diff.AttrsChanged);
        Assert.Equal([3, 12, 22], after.Select(e => e.Line));
        Assert.Equal(before.Select(e => (e.Id, e.Attrs)), after.Select(e => (e.Id, e.Attrs)));
        // only the edges whose line moved are written: a re-push never rewrites every edge
        Assert.Equal([("graph-edge", "update", before[1].Id), ("graph-edge", "update", before[2].Id)],
            (await LogSince(h, seen)).Order());

        // a line that is no longer known is cleared; one that never was known stays unknown without a write
        seen = await LogCount(h);
        Assert.Equal(new EdgeDiff(0, 0, 3),
            await Write(h, [Ref("a", "b", 3, """{"soft":false}"""), Ref("a", "c"), Ref("a", "d", 22)], null));
        Assert.Equal([("graph-edge", "update", before[1].Id)], await LogSince(h, seen));
        Assert.Equal([3, null, 22], (await Edges(h)).Select(e => e.Line));
    }

    [Fact]
    public async Task Refresh_EdgeAttrsAnotherWriteRewroteInPlace_AreWrittenAgain()
    {
        // another writer rewrites an edge's attributes in place: the slot's stamp must move, or the next refresh trusts its own
        // last write
        await using var h = await GraphTestHost.CreateAsync();
        var root = Directory.CreateTempSubdirectory("aghub-attrs-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "A.csproj"), "<Project Sdk=\"x\" />");
            var indexer = new Indexer(h.Graph, h.Ubt, [new ProjectFileAttrs()], [], []);
            var request = new IndexRequest([new IndexRoot(root, h.Personal)]);
            await indexer.IndexAsync(request, ChangeContext.Hub, Ct);
            var key = Assert.Single(await Edges(h)).SourcePath!;
            var rootKey = TextRefScan.NormalizePath(root)!;
            var before = Assert.Single((await h.Graph.SlotStampsAsync(rootKey, Ct))!).Value;

            var stale = await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:attr-test", key,
                [
                    new EdgeDraft(new NodeRef(NodeKinds.SolutionProject, key), EdgeKinds.Implements,
                        new NodeRef(NodeKinds.File, key), 1, 7, """{"quiet":false}""")
                ],
                ChangeContext.Owner, Ct);

            Assert.Equal((0, 0, 1), (stale.Added, stale.Removed, stale.AttrsChanged));
            Assert.NotEqual(before, Assert.Single((await h.Graph.SlotStampsAsync(rootKey, Ct))!).Value);
            await indexer.IndexAsync(request, ChangeContext.Hub, Ct);
            var edge = Assert.Single(await Edges(h));
            Assert.Equal(("""{"quiet":true}""", 1), (edge.Attrs, edge.Line));

            // a line alone rewritten by another writer moves the stamp too, and the next refresh puts it back
            before = Assert.Single((await h.Graph.SlotStampsAsync(rootKey, Ct))!).Value;
            await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:attr-test", key,
                [
                    new EdgeDraft(new NodeRef(NodeKinds.SolutionProject, key), EdgeKinds.Implements,
                        new NodeRef(NodeKinds.File, key), 1, 9, """{"quiet":true}""")
                ],
                ChangeContext.Owner, Ct);
            Assert.NotEqual(before, Assert.Single((await h.Graph.SlotStampsAsync(rootKey, Ct))!).Value);
            await indexer.IndexAsync(request, ChangeContext.Hub, Ct);
            Assert.Equal(1, Assert.Single(await Edges(h)).Line);
        }
        finally
        {
            TempDirs.DeleteTree(root);
        }
    }

    [Fact]
    public async Task SlotStamp_TwoEdgesSwapTheirConfidences_Changes()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, [Ref("a", "b") with { Confidence = 0.25 }, Ref("a", "c") with { Confidence = 0.75 }], null);
        var before = Assert.Single((await h.Graph.SlotStampsAsync("C:/attrs", Ct))!).Value;

        // the sum of the confidences stays 1.0: only a per-edge mark sees the swap
        var diff = await Write(h, [Ref("a", "b") with { Confidence = 0.75 }, Ref("a", "c") with { Confidence = 0.25 }],
            null);

        Assert.Equal(new EdgeDiff(0, 0, 2), diff);
        Assert.Equal([0.75, 0.25], (await Edges(h)).Select(e => e.Confidence));
        Assert.NotEqual(before, Assert.Single((await h.Graph.SlotStampsAsync("C:/attrs", Ct))!).Value);
    }

    [Fact]
    public async Task ChangeInstants_LeaveOutALineMoveAndASchemaRow()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, [Ref("a", "b", 3)], null);
        var t0 = h.Db.Time.GetUtcNow();
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        await Write(h, [Ref("a", "b", 5)], null); // the line alone moved: no instant of the map
        // a migration's row for the edge (LogSchemaSync), two minutes after its creation: no instant either
        h.Db.Sql("""
                 INSERT INTO log_Change (At, Entity, EntityId, Op, After, Changed, Session, Account, Model, Agent, Tokens, OrgId, ProjectId, WriteId)
                 SELECT At + 120000, Entity, EntityId, 'schema', After, NULL, Session, Account, Model, Agent, Tokens, OrgId, ProjectId, NULL
                 FROM log_Change WHERE Entity = 'graph-edge' AND Op = 'create'
                 """);
        h.Db.Time.Advance(TimeSpan.FromMinutes(2));
        await Write(h, [Ref("a", "b", 6, """{"soft":true}""")],
            null); // its attributes changed (and its line): an instant
        var t3 = h.Db.Time.GetUtcNow();
        var ids = new[] { (await h.Graph.NodeAsync(T("a"), Ct))!.Id, (await h.Graph.NodeAsync(T("b"), Ct))!.Id };

        var all = await h.Graph.ChangeInstantsAsync(ids, [h.Personal], t3.AddSeconds(1), 20, Ct);
        var from = await h.Graph.ChangeInstantsAsync(ids, [h.Personal], t0, 20, Ct);

        Assert.Equal(4,
            (await h.Db.LogAsync()).Count(r =>
                r.Entity == "graph-edge")); // create, line, schema, attrs: positive control
        Assert.Equal([t3, t0], all.Before);
        Assert.Equal([t3], from.After);
    }

    // the picture's read keeps out a line move, a schema row and a node's own row before an edge reaches it
    [Fact]
    public async Task ChangeInstants_ShownPicture_LeavesOutALineMoveASchemaRowAndANodeRowBeforeItsEdge()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, [Ref("a", "b", 3)], null);
        var t0 = h.Db.Time.GetUtcNow();
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        var t1 = h.Db.Time.GetUtcNow();
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(T("c"), "c")], ChangeContext.Owner,
            Ct); // no edge reaches c yet
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        var t2 = h.Db.Time.GetUtcNow();
        await Write(h, [Ref("a", "b", 5)], null); // the line alone moved
        h.Db.Sql("""
                 INSERT INTO log_Change (At, Entity, EntityId, Op, After, Changed, Session, Account, Model, Agent, Tokens, OrgId, ProjectId, WriteId)
                 SELECT At + 150000, Entity, EntityId, 'schema', After, NULL, Session, Account, Model, Agent, Tokens, OrgId, ProjectId, NULL
                 FROM log_Change WHERE Entity = 'graph-edge' AND Op = 'create'
                 """);
        var schemaAt = t0.AddMilliseconds(150000);
        h.Db.Time.Advance(TimeSpan.FromMinutes(2));
        var t3 = h.Db.Time.GetUtcNow();
        await Write(h, [Ref("a", "b", 5), Ref("a", "c", 7)], null); // an edge reaches c
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        var t4 = h.Db.Time.GetUtcNow();
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(T("c"), "c renamed")], ChangeContext.Owner, Ct);
        long[] all =
        [
            (await h.Graph.NodeAsync(T("a"), Ct))!.Id, (await h.Graph.NodeAsync(T("b"), Ct))!.Id,
            (await h.Graph.NodeAsync(T("c"), Ct))!.Id
        ];

        var shown = await h.Graph.ChangeInstantsAsync(all, [h.Personal], t4.AddSeconds(1), 20, Ct, all, all[0]);
        var plain = await h.Graph.ChangeInstantsAsync(all, [h.Personal], t4.AddSeconds(1), 20, Ct);

        // positive controls: the line move and the schema row are in the log, and c's early row counts where no picture is given
        var log = await h.Db.LogAsync();
        Assert.Contains(log, r => r.Entity == "graph-edge" && r.Op == "schema");
        Assert.Single(log, r => r.Entity == "graph-edge" && r.Op == "update");
        Assert.Contains(t1, plain.Before);
        Assert.Equal([t4, t3, t0], shown.Before);
        Assert.DoesNotContain(t2, plain.Before);
        Assert.DoesNotContain(schemaAt, plain.Before);
    }

    [Fact]
    public async Task Replace_TheSameFileUnderAnotherLetterCase_KeepsOneRowPerNode_ReSpelled()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(),
            "a path in another letter case is the same file on Windows only");
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, [], [new NodeAttrDraft(T("a"), """{"rows":1}"""), new NodeAttrDraft(T("b"), """{"rows":2}""")]);
        var before = await Attrs(h);
        var upper = Slot.ToUpperInvariant();

        await Write(h, [], [new NodeAttrDraft(T("a"), """{"rows":1}""")], slot: upper);

        // the row of the node still attributed is re-spelled, never doubled; the other is removed with the old spelling
        Assert.Equal([(before[0].Id, upper, false), (before[1].Id, Slot, true)],
            (await Attrs(h, false)).Select(r => (r.Id, r.SourcePath, r.IsRemoved)));
        Assert.Equal([new ParsedSlot(Origin, upper, 0, 1)], await h.Graph.ParsedSourcesOfAsync([Origin], Ct));
    }

    private static string JsonOfBytes(int bytes)
    {
        return "{\"v\":\"" + new string('a', bytes - 8) + "\"}";
    }

    [Fact]
    public async Task Attr_Over64KiB_Refused()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await Write(h, [Ref("a", "b")], [new NodeAttrDraft(T("a"), """{"rows":10}""")]);
        var seen = await LogCount(h);

        var node = await Assert.ThrowsAsync<RefusedException>(() =>
            Write(h, [Ref("a", "c")], [new NodeAttrDraft(T("a"), JsonOfBytes(AttrJson.MaxNodeBytes + 1))]));
        var edge = await Assert.ThrowsAsync<RefusedException>(() =>
            Write(h, [Ref("a", "c", null, JsonOfBytes(AttrJson.MaxEdgeBytes + 1))], []));

        Assert.Equal((64 * 1024, 4 * 1024), (AttrJson.MaxNodeBytes, AttrJson.MaxEdgeBytes));
        Assert.Contains(Slot, node.Message, StringComparison.Ordinal);
        Assert.Contains(Slot, edge.Message, StringComparison.Ordinal);
        Assert.Empty(await LogSince(h,
            seen)); // the slot is refused whole: its edges and its attributes are as they were
        // the cap counts the canonical form, in UTF-8 bytes: at the cap it is written, whitespace around it or not
        await Write(h, [Ref("a", "b", null, " " + JsonOfBytes(AttrJson.MaxEdgeBytes))],
            [new NodeAttrDraft(T("a"), " " + JsonOfBytes(AttrJson.MaxNodeBytes))]);
        Assert.Equal(AttrJson.MaxNodeBytes, Assert.Single(await Attrs(h)).Json.Length);
        var twoByteLetters = "{\"v\":\"" + new string('é', AttrJson.MaxEdgeBytes / 2) + "\"}";
        await Assert.ThrowsAsync<RefusedException>(() => Write(h, [Ref("a", "b", null, twoByteLetters)], []));
    }

    [Theory]
    [InlineData("[1]")]
    [InlineData("\"text\"")]
    [InlineData("{\"a\":")]
    [InlineData("")]
    public async Task Attr_NotAJsonObject_Refused(string json)
    {
        await using var h = await GraphTestHost.CreateAsync();
        var seen = await LogCount(h);

        var node = await Assert.ThrowsAsync<RefusedException>(() => Write(h, [], [new NodeAttrDraft(T("a"), json)]));
        var edge = await Assert.ThrowsAsync<RefusedException>(() => Write(h, [Ref("a", "b", null, json)], null));

        Assert.Contains(Slot, node.Message, StringComparison.Ordinal);
        Assert.Contains(Slot, edge.Message, StringComparison.Ordinal);
        Assert.Empty(await LogSince(h, seen));
    }

    [Fact]
    public async Task Attr_TwoDraftsOfOneNode_Refused()
    {
        await using var h = await GraphTestHost.CreateAsync();

        var ex = await Assert.ThrowsAsync<RefusedException>(() =>
            Write(h, [], [new NodeAttrDraft(T("a"), """{"x":1}"""), new NodeAttrDraft(T("a"), """{"x":2}""")]));

        Assert.Contains(Slot, ex.Message, StringComparison.Ordinal);
        Assert.Empty(await Attrs(h, false));
    }

    [Fact]
    public void Canonical_KeysInOrdinalOrder_NoWhitespace_ArraysAndNumbersAsWritten_VolatileDropped()
    {
        Assert.Equal("""{"B":1.50,"a":[3,1,{"x":null,"y":"é \" \\"}],"b":{"a":false,"c":true}}""",
            AttrJson.Canonical("""
                               { "b": { "c": true, "observedAt": "now", "a": false }, "a": [ 3, 1, { "y": "\u00e9 \" \\", "x": null } ], "B": 1.50,
                                 "observedAt": "2026-10-10" }
                               """));
        Assert.Equal("{}", AttrJson.Canonical(" { } "));
        Assert.Equal(AttrJson.Canonical("""{"a":1,"b":2}"""),
            AttrJson.Canonical(AttrJson.Canonical("""{"b":2,"a":1}""")));
        Assert.Throws<RefusedException>(() => AttrJson.Canonical("[]"));
        Assert.Throws<RefusedException>(() => AttrJson.Canonical("{"));
    }

    /// <summary>The model the code holds is the model the migrations build.</summary>
    [Fact]
    public async Task Migration_NodeAttrsAndEdgeLines_IsTheModel()
    {
        await using var h = await GraphTestHost.CreateAsync();

        var (pending, _, logged) = await h.Db.Reader.ReadAsync<GraphDbContext, (bool, string, string?)>((db, _) =>
            Task.FromResult((
                db.Database.HasPendingModelChanges(), db.Database.GetMigrations().Single(m => m.EndsWith("_NodeAttrsAndEdgeLines", StringComparison.Ordinal)),
                LogVerifier.LoggedTables(db).GetValueOrDefault("graph-node-attr"))), Ct);

        Assert.False(pending);
        Assert.Equal("graph_NodeAttr",
            logged); // every backup checks the table against the change log (HubModules.BackupTables reads the model)
        Assert.Equal(0, await h.Db.ScalarAsync("SELECT count(*) FROM graph_NodeAttr"));
        Assert.Equal(2,
            await h.Db.ScalarAsync(
                "SELECT count(*) FROM pragma_table_info('graph_Edge') WHERE name IN ('Line', 'Attrs') AND \"notnull\" = 0"));
    }

    /// <summary>Attributes of every project file: its node and its first edge carry some. Not file-only: parsed in every run.</summary>
    private sealed class ProjectFileAttrs : IGraphParser
    {
        public string Name => "attr-test";

        public bool Accepts(string path)
        {
            return path.EndsWith(".csproj", StringComparison.Ordinal);
        }

        public ParseResult Parse(ParseInput input)
        {
            var file = new NodeRef(NodeKinds.File, input.Path);
            var project = new NodeRef(NodeKinds.SolutionProject, input.Path);
            // a project file without an Sdk is a slot of attributes alone
            // the edge's line is where the element stands; the attributes say whether the file names v2
            var line =
                input.Text.Split('\n').TakeWhile(l => !l.Contains("<Project", StringComparison.Ordinal)).Count() + 1;
            var v2 = input.Text.Contains("v2", StringComparison.Ordinal) ? "true" : "false";
            return new ParseResult([],
                input.Text.Contains("Sdk", StringComparison.Ordinal)
                    ? [new EdgeDraft(project, EdgeKinds.Implements, file, 1, line, """{ "quiet": true }""")]
                    : [],
                [new NodeAttrDraft(project, $$"""{ "v2": {{v2}}, "sdk": true }""", 1)]);
        }
    }

    /// <summary>Merges the foreign keys to one table into one edge whose attributes list every column.</summary>
    private sealed class ForeignKeys : IGraphParser
    {
        public string Name => "fk-test";

        public bool Accepts(string path)
        {
            return path.EndsWith(".fk", StringComparison.Ordinal);
        }

        public ParseResult Parse(ParseInput input)
        {
            var from = T(Path.GetFileNameWithoutExtension(input.Path));
            var keys = input.Text.Split('\n').Select((text, i) =>
                    (Words: text.Split(' ', StringSplitOptions.RemoveEmptyEntries), Line: i + 1))
                .Where(l => l.Words is ["fk", _, _, ..]).ToList();
            return new ParseResult([], [
                .. keys.GroupBy(k => k.Words[1], StringComparer.Ordinal).Select(g => new EdgeDraft(from,
                    EdgeKinds.References, T(g.Key), 1,
                    g.First().Line,
                    "{\"refs\":[" + string.Join(",",
                        g.Select(k =>
                            $$"""{"soft":{{(k.Words.Length > 3 ? "true" : "false")}},"column":"{{k.Words[2]}}"}""")) +
                    "]}"))
            ]);
        }
    }
}
