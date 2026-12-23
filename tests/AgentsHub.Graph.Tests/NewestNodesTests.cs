using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph.Tests;

/// <summary><see cref="IGraphService.NewestNodesAsync" />: one bounded page of a kind, newest first.</summary>
public sealed class NewestNodesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NewestNodes_MoreThanThePage_LimitAppliesAndTheNextPageGoesOn()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await AddAsync(h, h.Personal, "file:1.cs", "file:2.cs", "file:3.cs", "file:4.cs", "file:5.cs");

        var first = await h.Graph.NewestNodesAsync(NodeKinds.File, [h.Personal], null, 2, Ct);
        var second = await h.Graph.NewestNodesAsync(NodeKinds.File, [h.Personal], first[^1].Id, 2, Ct);
        var last = await h.Graph.NewestNodesAsync(NodeKinds.File, [h.Personal], second[^1].Id, 2, Ct);

        Assert.Equal(["5.cs", "4.cs"], first.Select(n => n.Ref.Key), StringComparer.Ordinal);
        Assert.Equal(["3.cs", "2.cs"], second.Select(n => n.Ref.Key), StringComparer.Ordinal);
        Assert.Equal(["1.cs"], last.Select(n => n.Ref.Key), StringComparer.Ordinal);
    }

    [Fact]
    public async Task NewestNodes_OtherKindsAndOrganisations_TakeNoPlaceInThePage()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await AddAsync(h, h.Personal, "file:mine.cs");
        await AddAsync(h, h.Work, "file:theirs.cs");
        await AddAsync(h, h.Personal, "doc:readme");

        var nodes = await h.Graph.NewestNodesAsync(NodeKinds.File, [h.Personal], null, 1, Ct);

        Assert.Equal(["mine.cs"], nodes.Select(n => n.Ref.Key), StringComparer.Ordinal);
    }

    /// <summary>A page is a seek in the kind's own index, already in id order: no scan of the kind and no sort.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(500L)]
    public async Task NewestNodes_Page_UsesTheKindIndexWithoutASort(long? below)
    {
        await using var h = await GraphTestHost.CreateAsync();

        var plan = await h.Db.Reader.ReadAsync<GraphDbContext, List<string>>(async (db, c) =>
        {
            await using var cmd = GraphService.NewestNodes(db, NodeKinds.File, [h.Personal, h.Work], below, 100)
                .CreateDbCommand();
            cmd.CommandText = "EXPLAIN QUERY PLAN " + cmd.CommandText;
            var lines = new List<string>();
            await using var r = await cmd.ExecuteReaderAsync(c);
            while (await r.ReadAsync(c))
                lines.Add(r.GetString(3));
            return lines;
        }, Ct);

        Assert.Contains(plan, line => line.Contains("USING INDEX IX_graph_Node_Kind (", StringComparison.Ordinal));
        Assert.DoesNotContain(plan, line => line.Contains("TEMP B-TREE", StringComparison.Ordinal));
    }

    private static Task AddAsync(GraphTestHost h, long org, params string[] nodes)
    {
        return h.Graph.UpsertNodesAsync(org,
            [.. nodes.Select(n => n.Split(':')).Select(p => new NodeDraft(new NodeRef(p[0], p[1]), p[1]))],
            ChangeContext.Owner, Ct);
    }
}
