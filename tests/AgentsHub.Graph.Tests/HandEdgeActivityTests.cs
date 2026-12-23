using AgentsHub.Graph.Domain;

namespace AgentsHub.Graph.Tests;

/// <summary>The Graph activity feed: hand-made edges added and removed, newest first, nothing the caller may not see.</summary>
public class HandEdgeActivityTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly ChangeContext Agent = new("s-1234567890", null, null, "claude", null);

    private static NodeRef Doc(string key)
    {
        return new NodeRef(NodeKinds.Doc, key);
    }

    private static string Show(HandEdgeActivity a)
    {
        return $"{a.What}: {a.From} -{a.Kind}-> {a.To} by {a.By}";
    }

    [Fact]
    public async Task HandEdges_OfTheOrganisation_NewestFirst_NoParserOrOtherOrganisationsEdge()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal, [new NodeDraft(Doc("a"), "a"), new NodeDraft(Doc("b"), "b")],
            ChangeContext.Owner, Ct);
        await h.Graph.UpsertNodesAsync(h.Work, [new NodeDraft(Doc("w1"), "w1"), new NodeDraft(Doc("w2"), "w2")],
            ChangeContext.Owner, Ct);
        var link = await h.Graph.LinkAsync(Doc("a"), EdgeKinds.Relates, Doc("b"), Agent, Ct);
        await h.Graph.LinkAsync(Doc("w1"), EdgeKinds.Relates, Doc("w2"), Agent, Ct);
        await h.Graph.ReplaceEdgesAsync(h.Personal, "parser:skills", "C:/x/SKILL.md",
            [new EdgeDraft(Doc("b"), EdgeKinds.References, Doc("a"))], ChangeContext.Hub, Ct);
        await h.Graph.UnlinkAsync(link, ChangeContext.Owner, Ct);

        var page = await h.Graph.HandEdgeActivityAsync([h.Personal], null, null, 50, Ct);

        Assert.Equal(
        [
            "edge removed by hand: doc:a -relates-> doc:b by owner",
            "edge added by hand: doc:a -relates-> doc:b by s:s-123456"
        ], page.Items.Select(Show), StringComparer.Ordinal);
        Assert.False(page.More);
    }

    [Fact]
    public async Task HandEdges_AnEndNotAdmitted_TheRowIsNotSaid()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal,
            [new NodeDraft(Doc("a"), "a"), new NodeDraft(Doc("b"), "b"), new NodeDraft(Doc("hidden"), "hidden")],
            ChangeContext.Owner, Ct);
        await h.Graph.LinkAsync(Doc("a"), EdgeKinds.Relates, Doc("b"), Agent, Ct);
        await h.Graph.LinkAsync(Doc("a"), EdgeKinds.Relates, Doc("hidden"), Agent, Ct);

        var page = await h.Graph.HandEdgeActivityAsync([h.Personal],
            (nodes, _) => Task.FromResult<IReadOnlySet<long>>(nodes.Where(n => !string.Equals(n.Ref.Key, "hidden", StringComparison.Ordinal)).Select(n => n.Id)
                .ToHashSet()), null, 50, Ct);

        Assert.Equal(["edge added by hand: doc:a -relates-> doc:b by s:s-123456"], page.Items.Select(Show), StringComparer.Ordinal);
    }

    [Fact]
    public async Task HandEdges_Paged_TheNextPageStartsBeforeTheLastRow()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Personal,
            [new NodeDraft(Doc("a"), "a"), new NodeDraft(Doc("b"), "b"), new NodeDraft(Doc("c"), "c")],
            ChangeContext.Owner, Ct);
        await h.Graph.LinkAsync(Doc("a"), EdgeKinds.Relates, Doc("b"), Agent, Ct);
        await h.Graph.LinkAsync(Doc("a"), EdgeKinds.Relates, Doc("c"), Agent, Ct);

        var first = await h.Graph.HandEdgeActivityAsync([h.Personal], null, null, 1, Ct);
        var second = await h.Graph.HandEdgeActivityAsync([h.Personal], null, first.Items[^1].Seq, 1, Ct);

        Assert.True(first.More);
        Assert.Equal([Doc("c"), Doc("b")], first.Items.Concat(second.Items).Select(i => i.To));
        await Assert.ThrowsAsync<RefusedException>(() => h.Graph.HandEdgeActivityAsync([h.Personal], null, null, 0, Ct));
    }
}
