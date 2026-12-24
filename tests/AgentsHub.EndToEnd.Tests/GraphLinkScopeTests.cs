using AgentsHub.Core;
using AgentsHub.Core.Queue;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     <c>aghub graph link</c> takes <c>graph show</c>'s scope: an end out of scope answers as a missing node and nothing
///     is written. The world is <see cref="AtlasPipeMemoryScopeTests" />'s.
/// </summary>
public sealed class GraphLinkScopeTests(SharedWorld world) : IClassFixture<SharedWorld>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<AtlasPipeMemoryScopeTests.Seeded> SeedAsync()
    {
        return await world.GetAsync(AtlasPipeMemoryScopeTests.BuildAsync, async w =>
        {
            await w.Hub.DisposeAsync();
            TempDirs.DeleteTree(w.P2Repo);
        });
    }

    private static Envelope At(string cwd)
    {
        return new Envelope { Agent = "codex", Session = "s-link", Cwd = cwd };
    }

    private static Task<GraphLinkReply> LinkAsync(AtlasPipeMemoryScopeTests.Seeded s, Envelope from, string a, string b,
        string org = "")
    {
        return s.Hub.Services.GetRequiredService<MemoryGrpcService>().GraphLink(
            new GraphLinkRequest { Envelope = from, From = a, Kind = "references", To = b, Org = org },
            new ReplayCallContext("test", Ct));
    }

    private static async Task<string> NodeAsync(AtlasPipeMemoryScopeTests.Seeded s, string org, string kind,
        string key)
    {
        var id = (await s.Hub.Services.GetRequiredService<IUbtService>().OrgsAsync(Ct)).Single(o => string.Equals(o.Name, org, StringComparison.Ordinal)).Id;
        await s.Hub.Services.GetRequiredService<IGraphService>()
            .UpsertNodesAsync(id, [new NodeDraft(new NodeRef(kind, key), key)], ChangeContext.Owner, Ct);
        return kind + ":" + key;
    }

    private static async Task<int> EdgesAsync(AtlasPipeMemoryScopeTests.Seeded s, string from, string node)
    {
        var colon = node.IndexOf(':', StringComparison.Ordinal);
        var to = new NodeRef(node[..colon], node[(colon + 1)..]);
        return (await s.Hub.Services.GetRequiredService<IGraphService>()
                .EdgesToAsync([to], EdgeKinds.References, Ct))
            .Count(e => string.Equals(e.From.Ref.ToString(), from, StringComparison.Ordinal));
    }

    [Fact]
    public async Task GraphLink_EndOutOfScope_AnswersAsAMissingNodeAndWritesNothing()
    {
        var s = await SeedAsync();
        var wk = At(s.Hub.Root("work-repo"));
        var mine = await NodeAsync(s, MemoryHub.WorkOrg, NodeKinds.Skill, "scope-wk-skill");

        foreach (var hidden in new[] { "file:" + s.P2, s.Card, s.Fact })
        {
            var refused = await Assert.ThrowsAsync<NotFoundException>(() => LinkAsync(s, wk, mine, hidden));
            var kind = hidden[..hidden.IndexOf(':', StringComparison.Ordinal)];
            var none = await Assert.ThrowsAsync<NotFoundException>(() => LinkAsync(s, wk, mine, kind + ":no-such-node"));
            Assert.Equal(none.Message.Replace(kind + ":no-such-node", hidden, StringComparison.Ordinal), refused.Message);
            Assert.Equal(0, await EdgesAsync(s, mine, hidden));
        }

        // out of every project only the personal organisations are visible
        var solo = await NodeAsync(s, MemoryHub.PersonalOrg, NodeKinds.Skill, "scope-solo");
        var outside = await Assert.ThrowsAsync<NotFoundException>(() =>
            LinkAsync(s, At(s.Hub.Root("elsewhere")), solo, mine));
        Assert.Equal($"node {mine} does not exist", outside.Message);
    }

    [Fact]
    public async Task GraphLink_OwnScope_LinksAsBefore()
    {
        var s = await SeedAsync();
        var p2 = At(s.P2Repo);
        var from = await NodeAsync(s, MemoryHub.WorkOrg, NodeKinds.Skill, "scope-p2-skill");

        var first = await LinkAsync(s, p2, from, s.Card);
        var again = await LinkAsync(s, p2, from, s.Card);

        Assert.True(first.EdgeId > 0);
        Assert.Equal(first.EdgeId, again.EdgeId);
        Assert.Equal(1, await EdgesAsync(s, from, s.Card));
    }

    /// <summary>A fact with no graph node yet: a link is what writes it.</summary>
    private static async Task<NodeRef> FactWithoutNodeAsync(AtlasPipeMemoryScopeTests.Seeded s, string repo, string text)
    {
        var sv = s.Hub.Services;
        var project = (await sv.GetRequiredService<IUbtService>().ProjectForPathAsync(repo, Ct))!;
        var fact = await sv.GetRequiredService<IMemoryService>().AddFactAsync(
            new NewFact(project.OrgId, project.Id, FactType.Project, text), ChangeContext.Owner, Ct);
        var node = new NodeRef(NodeKinds.Fact, fact.DisplayId);
        Assert.Null(await sv.GetRequiredService<IGraphService>().NodeAsync(node, Ct));
        return node;
    }

    [Fact]
    public async Task GraphLink_HiddenFactWithoutNode_NoNodeWritten()
    {
        var s = await SeedAsync();
        var hidden = await FactWithoutNodeAsync(s, s.P2Repo, "P2's fact stored without a node.");
        var mine = await NodeAsync(s, MemoryHub.WorkOrg, NodeKinds.Skill, "scope-hidden-fact-skill");

        var refused = await Assert.ThrowsAsync<NotFoundException>(() =>
            LinkAsync(s, At(s.Hub.Root("work-repo")), mine, hidden.ToString()));

        Assert.Equal($"node {hidden} does not exist", refused.Message);
        Assert.Null(await s.Hub.Services.GetRequiredService<IGraphService>().NodeAsync(hidden, Ct));
    }

    [Fact]
    public async Task GraphLink_VisibleFactToAnotherOrganisationsNode_NothingWritten()
    {
        var s = await SeedAsync();
        var fact = await FactWithoutNodeAsync(s, s.Hub.Root("work-repo"), "WK's fact stored without a node.");
        var personal = await NodeAsync(s, MemoryHub.PersonalOrg, NodeKinds.Skill, "scope-unseen-personal");

        var refused = await Assert.ThrowsAsync<NotFoundException>(() =>
            LinkAsync(s, At(s.Hub.Root("work-repo")), fact.ToString(), personal, MemoryHub.WorkOrg));

        Assert.Equal($"node {personal} does not exist", refused.Message);
        Assert.Null(await s.Hub.Services.GetRequiredService<IGraphService>().NodeAsync(fact, Ct));
    }

    [Fact]
    public async Task GraphLink_AcrossOrganisations_OnlyWhenBothEndsAreSeen()
    {
        var s = await SeedAsync();
        var personal = await NodeAsync(s, MemoryHub.PersonalOrg, NodeKinds.Skill, "scope-personal");
        var work = await NodeAsync(s, MemoryHub.WorkOrg, NodeKinds.Skill, "scope-work");

        var named = await Assert.ThrowsAsync<NotFoundException>(() =>
            LinkAsync(s, At(s.Hub.Root("work-repo")), personal, work, MemoryHub.WorkOrg));
        Assert.Equal($"node {personal} does not exist", named.Message);
        await Assert.ThrowsAsync<NotFoundException>(() => LinkAsync(s, At(s.Hub.Root("elsewhere")), personal, work));
        Assert.Equal(0, await EdgesAsync(s, personal, work));

        Assert.True((await LinkAsync(s, At(s.Hub.Root("work-repo")), personal, work)).EdgeId > 0);
        Assert.Equal(1, await EdgesAsync(s, personal, work));
    }
}
