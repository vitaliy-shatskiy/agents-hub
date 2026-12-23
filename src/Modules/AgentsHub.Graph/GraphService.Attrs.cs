using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph;

public sealed partial class GraphService
{
    /// <summary>
    ///     Makes the slot's live rows exactly wanted; an unchanged row writes nothing. Returns rows added, removed or
    ///     rewritten.
    /// </summary>
    private static async Task<int> ReplaceAttrsAsync(GraphDbContext db, long orgId, string origin, string sourcePath,
        Dictionary<NodeRef, (string Json, int? Line)> wanted,
        Dictionary<NodeRef, GraphNode> byRef, HashSet<long> work, CancellationToken ct)
    {
        var mine = await db.NodeAttrs.Where(x => x.Origin == origin && x.SourcePath == sourcePath && !x.IsRemoved)
            .OrderBy(x => x.Id).ToListAsync(ct).ConfigureAwait(false);
        if (PathKeys.MatchesByCase(sourcePath))
        {
            // the same file under another casing: its rows are this file's; the exactly spelled ones win
            var exact = mine.Select(x => x.Id).ToHashSet();
            var pattern = AnyCase(sourcePath);
            var other = await db.NodeAttrs.Where(x =>
                    x.Origin == origin && !x.IsRemoved && EF.Functions.Like(x.SourcePath, pattern, "\\"))
                .OrderBy(x => x.Id).ToListAsync(ct).ConfigureAwait(false);
            mine.AddRange(other.Where(x =>
                !exact.Contains(x.Id) && string.Equals(x.SourcePath, sourcePath, StringComparison.OrdinalIgnoreCase)));
        }

        // by node id: two spellings of one node are one row, the first draft's
        var byNode = new Dictionary<long, (GraphNode Node, string Json, int? Line)>();
        foreach (var (node, (json, line)) in wanted)
            byNode.TryAdd(byRef[node].Id, (byRef[node], json, line));
        var changed = 0;
        foreach (var row in mine)
        {
            if (!byNode.Remove(row.NodeId, out var want))
            {
                row.IsRemoved = true;
                changed++;
                continue;
            }

            if (!string.Equals(row.SourcePath, sourcePath, StringComparison.Ordinal))
                row.SourcePath = sourcePath; // re-spelled, never duplicated
            // a row whose organisation changed is a change of who reads it
            var org = Stricter(orgId, want.Node.OrgId, work);
            if (!string.Equals(row.Json, want.Json, StringComparison.Ordinal) || row.OrgId != org)
                changed++;
            (row.Json, row.OrgId, row.SlotOrgId) = (want.Json, org, orgId);
            if (row.Line != want.Line)
                row.Line = want.Line;
        }

        foreach (var (nodeId, want) in byNode)
        {
            db.NodeAttrs.Add(new GraphNodeAttr
            {
                OrgId = Stricter(orgId, want.Node.OrgId, work), SlotOrgId = orgId, NodeId = nodeId, Origin = origin,
                SourcePath = sourcePath, Json = want.Json, Line = want.Line
            });
            changed++;
        }

        return changed;
    }
}
