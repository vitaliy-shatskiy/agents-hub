using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Persistence;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph;

public sealed partial class GraphService
{
    public async Task<int> PlaceNodesAsync(long orgId, IReadOnlyList<NodeRef> nodes, string origin, ChangeContext ctx,
        CancellationToken ct)
    {
        ValidPlacement(nodes, origin);
        var work = await WorkOrgsAsync(orgId, ct).ConfigureAwait(false);
        var refs = nodes.Distinct().ToList();
        return await WriteAsync(ctx, async (db, _, c) =>
        {
            var existing = new List<GraphNode>();
            foreach (var group in refs.GroupBy(r => r.Kind, StringComparer.Ordinal))
            {
                var keys = group.Select(r => r.Key).ToList();
                existing.AddRange(await db.Nodes.Where(n => n.Kind == group.Key && keys.Contains(n.Key)).ToListAsync(c)
                    .ConfigureAwait(false));
            }

            // the target need not see the source that named or flagged it; no writer fingerprints a task node
            foreach (var node in existing.Where(n => n.OrgId != orgId))
                (node.Label, node.IsUnresolved) = (node.Key, false);
            // UpsertAsync raises (edges and attributes follow); any other move is made here
            var raised = existing.Count(n => Stricter(n.OrgId, orgId, work) != n.OrgId);
            var moved = existing.Where(n => n.OrgId != orgId && Stricter(n.OrgId, orgId, work) == n.OrgId).ToList();
            foreach (var node in moved)
                node.OrgId = orgId;
            // tracked entities: UpsertAsync's query hands back the moved nodes as changed here
            await UpsertAsync(db, orgId, [.. refs.Select(r => new NodeDraft(r, r.Key))], work, true, c)
                .ConfigureAwait(false);
            if (moved.Count > 0)
                await ReclassPlacedEdgesAsync(db, moved, origin, work, c).ConfigureAwait(false);
            return raised + moved.Count;
        }, ct).ConfigureAwait(false);
    }

    private static void ValidPlacement(IReadOnlyList<NodeRef> nodes, string origin)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        foreach (var n in nodes)
        {
            ValidNode(n);
            // a task's key is a display id; another kind's key (a work path) would become visible where placed
            if (!string.Equals(n.Kind, NodeKinds.Task, StringComparison.Ordinal))
                throw new ArgumentException($"only task nodes are placed, not {n}", nameof(nodes));
        }

        // only the mirror's edges owe their class to their ends alone
        if (!string.Equals(origin, TaskLinkMirror.Origin, StringComparison.Ordinal))
            throw new ArgumentException(
                $"only the task-link mirror ({TaskLinkMirror.Origin}) places nodes, not {origin}", nameof(origin));
    }

    private static async Task ReclassPlacedEdgesAsync(GraphDbContext db, List<GraphNode> moved, string origin,
        HashSet<long> work, CancellationToken c)
    {
        var ids = moved.Select(n => n.Id).ToList();
        // this origin's and agents' links, removed ones too: any other origin's edge may owe its class to its source
        var edges = await db.Edges.Where(e =>
                (e.Origin == origin || e.Origin == AgentOrigin) &&
                (ids.Contains(e.FromId) || ids.Contains(e.ToId)))
            .ToListAsync(c).ConfigureAwait(false);
        var endIds = edges.SelectMany(e => new[] { e.FromId, e.ToId }).Distinct().ToList();
        // entities, not a projection: a projection would read the stored organisation, not the one set above
        var ends = (await db.Nodes.Where(n => endIds.Contains(n.Id)).ToListAsync(c).ConfigureAwait(false))
            .ToDictionary(n => n.Id, n => n.OrgId);
        foreach (var e in edges)
            e.OrgId = Stricter(ends[e.FromId], ends[e.ToId], work);
        await db.SaveChangesAsync(c).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates missing nodes and revives removed ones. With raiseOrg a work writer makes an existing node and its live
    /// edges work-class; without, it sets neither label nor flag there.
    /// </summary>
    private static async Task<Dictionary<NodeRef, GraphNode>> UpsertAsync(GraphDbContext db, long orgId,
        IReadOnlyList<NodeDraft> drafts,
        HashSet<long> work, bool raiseOrg, CancellationToken ct)
    {
        var result = await ExistingAsync(db, drafts, ct).ConfigureAwait(false);
        var nowWork = new List<long>();
        foreach (var d in drafts)
        {
            if (!result.TryGetValue(d.Ref, out var node))
            {
                node = new GraphNode
                {
                    OrgId = orgId, Kind = d.Ref.Kind, Key = d.Ref.Key, Label = d.Label,
                    IsUnresolved = d.IsUnresolved ?? false
                };
                db.Nodes.Add(node);
                result[d.Ref] = node;
                continue;
            }

            if (Revive(node, d, orgId, work, raiseOrg))
                nowWork.Add(node.Id);
        }

        if (nowWork.Count > 0)
            await RaiseRowsAsync(db, nowWork, orgId, work, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return result;
    }

    private static async Task<Dictionary<NodeRef, GraphNode>> ExistingAsync(GraphDbContext db,
        IReadOnlyList<NodeDraft> drafts, CancellationToken ct)
    {
        var result = new Dictionary<NodeRef, GraphNode>();
        foreach (var group in drafts.GroupBy(d => d.Ref.Kind, StringComparer.Ordinal))
        {
            var keys = group.Select(d => d.Ref.Key).Distinct(StringComparer.Ordinal).ToList();
            foreach (var n in await db.Nodes.Where(n => n.Kind == group.Key && keys.Contains(n.Key)).ToListAsync(ct)
                         .ConfigureAwait(false))
                result[new NodeRef(n.Kind, n.Key)] = n;
        }

        // a path key whose casing changed is found under its old casing and re-spelled, never doubled
        foreach (var group in drafts.Where(d => PathKeys.MatchesByCase(d.Ref.Key) && !result.ContainsKey(d.Ref))
                     .GroupBy(d => d.Ref.Kind, StringComparer.Ordinal).ToList())
        {
            var keys = group.Select(d => d.Ref.Key).Distinct(StringComparer.Ordinal).ToList();
            var found = (await AnyCaseAsync(db.Nodes.Where(n => n.Kind == group.Key), keys, ct).ConfigureAwait(false))
                .OrderBy(n => n.IsRemoved).ThenBy(n => n.Id).ToList();
            foreach (var n in found)
                Respell(n, keys, result);
        }

        return result;
    }

    private static void Respell(GraphNode n, List<string> keys, Dictionary<NodeRef, GraphNode> result)
    {
        var key = keys.FirstOrDefault(k => string.Equals(k, n.Key, StringComparison.OrdinalIgnoreCase));
        if (key is null || result.ContainsKey(new NodeRef(n.Kind, key)))
            return;
        // re-spelled only when the disk no longer spells the stored key, so two spellings of a missing file do not
        // flip it
        if (!string.Equals(PathKeys.Canonical(n.Key), n.Key, StringComparison.Ordinal))
            n.Key = key;
        result[new NodeRef(n.Kind, key)] = n;
    }

    private static bool Revive(GraphNode node, NodeDraft d, long orgId, HashSet<long> work, bool raiseOrg)
    {
        var raised = raiseOrg && Stricter(node.OrgId, orgId, work) != node.OrgId;
        if (raised)
            node.OrgId = orgId;
        node.IsRemoved = false;
        // a stricter writer that did not raise the node says nothing of it
        if (Stricter(node.OrgId, orgId, work) != node.OrgId)
            return raised;
        if (!string.Equals(d.Label, d.Ref.Key, StringComparison.Ordinal))
            node.Label = d.Label;
        if (d.IsUnresolved is { } unresolved)
            node.IsUnresolved = unresolved;
        return raised;
    }

    private static async Task RaiseRowsAsync(GraphDbContext db, List<long> nowWork, long orgId, HashSet<long> work,
        CancellationToken ct)
    {
        foreach (var e in await db.Edges
                     .Where(e => !e.IsRemoved && (nowWork.Contains(e.FromId) || nowWork.Contains(e.ToId)))
                     .ToListAsync(ct).ConfigureAwait(false))
            e.OrgId = Stricter(e.OrgId, orgId, work);
        foreach (var a in await db.NodeAttrs.Where(a => !a.IsRemoved && nowWork.Contains(a.NodeId)).ToListAsync(ct)
                     .ConfigureAwait(false))
            a.OrgId = Stricter(a.OrgId, orgId, work); // what is said about a work node is work-class too
    }
}
