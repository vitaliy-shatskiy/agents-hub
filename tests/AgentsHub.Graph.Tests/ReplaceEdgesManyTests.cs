using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Tests;

/// <summary>Many slots in one transaction: one <c>WriteId</c>, and nothing when one fails.</summary>
public class ReplaceEdgesManyTests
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

    private static IReadOnlyList<EdgeSlot> Slots(long org)
    {
        return
        [
            new(org, "parser:paths", "/a.md", [Cites(1, "/x.cs"), Cites(2, "/y.cs")]),
            new(org, "parser:commits", "/a.md", [Cites(1, "/z.cs")]),
            new(org, "parser:paths", "/b.md", [Cites(3, "/x.cs")])
        ];
    }

    [Fact]
    public async Task ReplaceEdgesMany_ThreeSlots_OneWriteIdOnEveryRow()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var before = (await h.Db.LogAsync()).Count;

        var diffs = await h.Graph.ReplaceEdgesManyAsync(Slots(h.Personal), Hub, None);

        var rows = (await h.Db.LogAsync()).Skip(before).ToList();
        Assert.Equal([2, 1, 1], diffs.Select(d => d.Added));
        Assert.Equal(4, rows.Count(r => string.Equals(r.Entity, "graph-edge", StringComparison.Ordinal)));
        Assert.Single(rows.Select(r => r.WriteId).Distinct());
        Assert.NotNull(rows[0].WriteId);
    }

    /// <summary>A slot without its edges is the caller's bug, named by its parameter; nothing is written.</summary>
    [Fact]
    public async Task ReplaceEdgesMany_SlotWithoutEdges_ArgumentNullOfEdgesNothingWritten()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var before = (await h.Db.LogAsync()).Count;

        // null! on purpose: the null a caller's bug hands in
        var refused = await Assert.ThrowsAsync<ArgumentNullException>(() => h.Graph.ReplaceEdgesManyAsync(
            [.. Slots(h.Personal), new EdgeSlot(h.Personal, "parser:paths", "/c.md", null!)], Hub, None));

        Assert.Equal(("edges", before), (refused.ParamName, (await h.Db.LogAsync()).Count));
    }

    [Fact]
    public async Task ReplaceEdgesMany_SameRowsAsOneCallPerSlot()
    {
        await using var batched = await GraphTestHost.CreateAsync();
        await using var single = await GraphTestHost.CreateAsync();

        await batched.Graph.ReplaceEdgesManyAsync(Slots(batched.Personal), Hub, None);
        foreach (var s in Slots(single.Personal))
            await single.Graph.ReplaceEdgesAsync(s.OrgId, s.Origin, s.SourcePath, s.Edges, Hub, None);

        Assert.Equal(await single.Db.AllTextAsync("graph_Edge"), await batched.Db.AllTextAsync("graph_Edge"));
        Assert.Equal(await single.Db.AllTextAsync("graph_Node"), await batched.Db.AllTextAsync("graph_Node"));
        // the integer columns too: ids in the same order, the same ends, revisions and organisations
        const string Numbers =
            "SELECT count(*) * 1000003 + sum(Id * 31 + FromId * 7 + ToId * 3 + Revision * 11 + OrgId * 13) FROM graph_Edge";
        Assert.Equal(await single.Db.ScalarAsync(Numbers), await batched.Db.ScalarAsync(Numbers));
    }

    [Fact]
    public async Task ReplaceEdgesMany_TheDatabaseRefusesALaterSlot_NoSlotWritten()
    {
        await using var h = await GraphTestHost.CreateAsync();
        var before = (await h.Db.LogAsync()).Count;
        var slots = Slots(h.Personal).ToList();
        slots.Add(new EdgeSlot(h.Personal, "parser:paths", "/c.md", [Cites(4, "/x.cs")]));
        // the database refuses the last slot's edge and names the edges the transaction holds by then: the three slots before it
        h.Db.Sql("""
                 CREATE TRIGGER refuse_c BEFORE INSERT ON graph_Edge WHEN NEW.SourcePath = '/c.md'
                 BEGIN SELECT RAISE(ABORT, 'refused after ' || (SELECT count(*) FROM graph_Edge) || ' edges'); END
                 """);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => h.Graph.ReplaceEdgesManyAsync(slots, Hub, None));

        Assert.Contains("refused after 4 edges", ex.ToString(), StringComparison.Ordinal);
        Assert.Equal(before, (await h.Db.LogAsync()).Count);
        Assert.Equal(0L, await h.Db.ScalarAsync("SELECT count(*) FROM graph_Edge"));
    }
}
