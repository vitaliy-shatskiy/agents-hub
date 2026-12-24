using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph;

public sealed partial class GraphService
{
    /// <summary>
    /// A slot written for another organisation takes along the nodes it held. A node another organisation's live slot
    /// also names stays (a node is one per kind and key, never split); a first mention moves nothing. A node leaving
    /// work for a laxer organisation drops its label and flag first. Returns the nodes moved.
    /// </summary>
    private static async Task<int> MoveNamedAsync(GraphDbContext db, long orgId, string origin, string sourcePath,
        Dictionary<NodeRef, GraphNode> byRef,
        IReadOnlyList<NodeDraft> drafts, HashSet<long> work, CancellationToken ct)
    {
        var elsewhere = byRef.Values.Where(n => n.OrgId != orgId).DistinctBy(n => n.Id).ToList();
        if (elsewhere.Count == 0)
            return 0;
        var slot = new SlotKey(origin, sourcePath);
        var (earlier, held) = await EarlierOrgsAsync(db, orgId, slot, work, ct).ConfigureAwait(false);
        var candidates = elsewhere.Where(n => earlier.Contains(n.OrgId) && held.Contains(n.Id)).ToList();
        if (candidates.Count == 0)
            return 0;
        var claims = await ClaimsAsync(db, slot, [.. candidates.Select(n => n.Id)], ct).ConfigureAwait(false);
        var moved = new HashSet<long>();
        foreach (var node in candidates)
        {
            if (claims[node.Id].Any(x => !x.Own && x.OrgId != orgId))
                continue; // another organisation's slot names it: kept there
            // a stricter organisation's writer may have named or flagged it; the target need not see that writer
            if (work.Contains(node.OrgId) && !work.Contains(orgId))
                (node.Label, node.IsUnresolved) = (node.Key, false);
            node.OrgId = orgId;
            moved.Add(node.Id);
        }

        foreach (var d in drafts.Where(d => moved.Contains(byRef[d.Ref].Id)))
        {
            if (!string.Equals(d.Label, d.Ref.Key, StringComparison.Ordinal))
                byRef[d.Ref].Label = d.Label;
            if (d.IsUnresolved is { } unresolved)
                byRef[d.Ref].IsUnresolved = unresolved;
        }

        return moved.Count;
    }

    // organisations other than orgId the slot's live rows were written for, and the nodes those rows name
    private static async Task<(HashSet<long> Earlier, HashSet<long> Held)> EarlierOrgsAsync(GraphDbContext db,
        long orgId, SlotKey slot, HashSet<long> work, CancellationToken ct)
    {
        var (origin, sourcePath, anyCase, pattern) = (slot.Origin, slot.SourcePath, slot.ByCase, slot.Pattern);
        var ownEdges = (await db.Edges.Where(e =>
                    !e.IsRemoved && e.Origin == origin &&
                    (anyCase ? EF.Functions.Like(e.SourcePath!, pattern, "\\") : e.SourcePath == sourcePath))
                .Select(e => new { e.FromId, e.ToId, e.OrgId, e.SlotOrgId, e.SourcePath }).ToListAsync(ct)
                .ConfigureAwait(false))
            .Where(e => slot.Owns(origin, e.SourcePath)).ToList();
        var ownAttrs = (await db.NodeAttrs.Where(a =>
                    !a.IsRemoved && a.Origin == origin &&
                    (anyCase ? EF.Functions.Like(a.SourcePath, pattern, "\\") : a.SourcePath == sourcePath))
                .Select(a => new { a.NodeId, a.OrgId, a.SlotOrgId, a.SourcePath }).ToListAsync(ct)
                .ConfigureAwait(false))
            .Where(a => slot.Owns(origin, a.SourcePath)).ToList();
        var held = ownEdges.SelectMany(e => new[] { e.FromId, e.ToId }).Concat(ownAttrs.Select(a => a.NodeId))
            .ToHashSet();
        var orgOf = await db.Nodes.Where(n => held.Contains(n.Id)).ToDictionaryAsync(n => n.Id, n => n.OrgId, ct)
            .ConfigureAwait(false);
        // a row without SlotOrgId: its own organisation, when not the one it would have now
        var earlier = ownEdges
            .Select(e => Earlier(e.SlotOrgId, e.OrgId,
                Stricter(orgId, Stricter(orgOf[e.FromId], orgOf[e.ToId], work), work)))
            .Concat(ownAttrs.Select(a => Earlier(a.SlotOrgId, a.OrgId, Stricter(orgId, orgOf[a.NodeId], work))))
            .OfType<long>().ToHashSet();
        return (earlier, held);

        long? Earlier(long? slotOrg, long rowOrg, long now)
        {
            if (slotOrg is { } recorded)
                return recorded == orgId ? null : recorded;
            return rowOrg == now ? null : rowOrg;
        }
    }

    // by node: every live edge and attribute row naming it, its slot's organisation and whether it is this slot's
    private static async Task<ILookup<long, (long Node, long OrgId, bool Own)>> ClaimsAsync(GraphDbContext db,
        SlotKey slot, List<long> ids, CancellationToken ct)
    {
        var edges = await db.Edges.Where(e => !e.IsRemoved && (ids.Contains(e.FromId) || ids.Contains(e.ToId)))
            .Select(e => new { e.FromId, e.ToId, OrgId = e.SlotOrgId ?? e.OrgId, e.Origin, e.SourcePath })
            .ToListAsync(ct).ConfigureAwait(false);
        var attrs = await db.NodeAttrs.Where(a => !a.IsRemoved && ids.Contains(a.NodeId))
            .Select(a => new { a.NodeId, OrgId = a.SlotOrgId ?? a.OrgId, a.Origin, a.SourcePath }).ToListAsync(ct)
            .ConfigureAwait(false);
        return edges.SelectMany(e => new[]
            {
                (Node: e.FromId, e.OrgId, Own: slot.Owns(e.Origin, e.SourcePath)),
                (Node: e.ToId, e.OrgId, Own: slot.Owns(e.Origin, e.SourcePath))
            })
            .Concat(attrs.Select(a => (Node: a.NodeId, a.OrgId, Own: slot.Owns(a.Origin, a.SourcePath))))
            .ToLookup(x => x.Node);
    }

    /// <summary>A parser slot: origin and source path, in any case where paths match by case.</summary>
    private sealed record SlotKey(string Origin, string SourcePath)
    {
        public bool ByCase { get; } = PathKeys.MatchesByCase(SourcePath);

        public string Pattern => ByCase ? AnyCase(SourcePath) : SourcePath;

        public bool Owns(string origin, string? path)
        {
            return string.Equals(origin, Origin, StringComparison.Ordinal) && path is not null
                && string.Equals(path, SourcePath,
                    ByCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
    }
}
