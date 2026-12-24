using AgentsHub.Core.Graphql;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Memory;
using AgentsHub.Storage;
using Grpc.Core;
using Wire = AgentsHub.Contracts;

namespace AgentsHub.Core;

/// <summary><c>aghub graph link</c>: an agent's link, within the scope <c>graph show</c> reads.</summary>
public sealed partial class MemoryGrpcService
{
    /// <summary>
    ///     Links two nodes the caller's scope sees; an end outside it answers as missing before anything is written, so a
    ///     cross-organisation edge needs both ends visible. A visible fact with no node yet gets one first.
    /// </summary>
    public override async Task<Wire.GraphLinkReply> GraphLink(Wire.GraphLinkRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var nodes = Graph;
        NodeRef[] ends = [Node(request.From), Node(request.To)];
        var ctx = HubGrpcService.Context(request.Envelope);
        var scope = await ScopeAsync(request.Envelope, "", request.Org, ct).ConfigureAwait(false);
        var orgs = await VisibleOrgsAsync(scope, ct).ConfigureAwait(false);
        foreach (var end in ends)
            await RequireFactInScopeAsync(end, scope, ct).ConfigureAwait(false);
        var memoryRule = GraphMemory.Of(_services, nodes, scope, orgs);
        // non-fact ends are admitted before a fact end's node is written: a refused link writes nothing
        await RequireSeenAsync([.. ends.Where(e => !string.Equals(e.Kind, NodeKinds.Fact, StringComparison.Ordinal))], orgs, memoryRule, ct)
            .ConfigureAwait(false);
        var facts = ends.Where(e => string.Equals(e.Kind, NodeKinds.Fact, StringComparison.Ordinal)).ToList();
        if (actions is not null)
            foreach (var end in facts)
                await actions.EnsureFactNodeAsync(end, ctx, ct).ConfigureAwait(false);
        await RequireSeenAsync(facts, orgs, memoryRule, ct).ConfigureAwait(false);
        return new Wire.GraphLinkReply
        { EdgeId = await nodes.LinkAsync(ends[0], request.Kind, ends[1], ctx, ct).ConfigureAwait(false) };
    }

    /// <summary>
    ///     Each of <paramref name="ends" /> is a node of the scope's organisations that its memory rule admits; else it is
    ///     missing.
    /// </summary>
    private async Task RequireSeenAsync(IReadOnlyList<NodeRef> ends, IReadOnlyCollection<long> orgs, GraphMemory rule,
        CancellationToken ct)
    {
        if (ends.Count == 0)
            return;
        var found = new List<NodeView>();
        foreach (var end in ends)
            found.Add(await Graph.NodeAsync(end, ct).ConfigureAwait(false) is { } view && orgs.Contains(view.OrgId)
                ? view
                : throw Missing(end));
        var admitted = await rule.Admit(found, ct).ConfigureAwait(false);
        for (var i = 0; i < ends.Count; i++)
            if (!admitted.Contains(found[i].Id))
                throw Missing(ends[i]);
    }

    /// <summary>
    ///     A fact end the scope does not see is missing before its node could be written (<c>EnsureFactNodeAsync</c>); a key
    ///     that names no fact is left to the graph.
    /// </summary>
    private async Task RequireFactInScopeAsync(NodeRef end, OrgScope scope, CancellationToken ct)
    {
        if (memory is null || !string.Equals(end.Kind, NodeKinds.Fact, StringComparison.Ordinal) || !FactRef.TryParse(end.Key, out var fact))
            return;
        if ((await memory.VisibleFactsAsync([fact.Id], scope, ct).ConfigureAwait(false)).Count == 0)
            throw Missing(end);
    }

    /// <summary>The graph's own answer for a node that does not exist (<c>GraphService.NodeOrThrowAsync</c>).</summary>
    private static NotFoundException Missing(NodeRef end)
    {
        return new NotFoundException($"node {end} does not exist");
    }
}
