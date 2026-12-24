using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing.Sessions;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph;

public sealed partial class GraphService
{
    public const int MaxSessionTexts = 20_000;

    private const int JsonChunk = 500;

    public Task<IReadOnlyList<SessionText>> SessionTextsAsync(IReadOnlyCollection<long> orgs, int limit,
        CancellationToken ct,
        IReadOnlyDictionary<long, long>? known = null, bool withReferences = false)
    {
        ArgumentNullException.ThrowIfNull(orgs);
        if (limit is < 1 or > MaxSessionTexts)
            throw new RefusedException($"limit {limit} is outside 1..{MaxSessionTexts}");
        var visible = orgs.ToList();
        return ReadAsync<IReadOnlyList<SessionText>>(async (db, c) =>
        {
            var rows = await (
                    from a in db.NodeAttrs
                    join n in db.Nodes on a.NodeId equals n.Id
                    where !a.IsRemoved && a.Origin == SessionSummaryParser.Origin && visible.Contains(a.OrgId)
                          && !n.IsRemoved && n.Kind == NodeKinds.SessionSummary && visible.Contains(n.OrgId)
                    orderby n.Id, a.Id
                    select new { n.Id, n.Key, n.Label, a.OrgId, AttrId = a.Id, a.Revision })
                .Take(limit).ToListAsync(c).ConfigureAwait(false);
            // one row per node: a node a second file also wrote is one summary
            var unique = rows.DistinctBy(r => r.Id).ToList();
            // words only for rows the caller does not hold at this revision
            var wanted = unique
                .Where(r => known is null || !known.TryGetValue(r.AttrId, out var rev) || rev != r.Revision)
                .Select(r => r.AttrId).ToList();
            var json = new Dictionary<long, string>();
            foreach (var chunk in wanted.Chunk(JsonChunk))
                foreach (var x in await db.NodeAttrs.Where(a => chunk.Contains(a.Id)).Select(a => new { a.Id, a.Json })
                             .ToListAsync(c).ConfigureAwait(false))
                    json[x.Id] = x.Json;
            // references as the push's work-term check reads them
            var refs = new Dictionary<long, List<SessionReference>>();
            if (withReferences)
                foreach (var chunk in unique.Select(r => r.Id).Chunk(JsonChunk))
                    foreach (var x in await (
                                 from e in db.Edges
                                 join t in db.Nodes on e.ToId equals t.Id
                                 where !e.IsRemoved && e.Origin == SessionSummaryParser.Origin && chunk.Contains(e.FromId)
                                 orderby e.Id
                                 select new { e.FromId, t.Kind, t.Key, t.Label }).ToListAsync(c).ConfigureAwait(false))
                        (refs.TryGetValue(x.FromId, out var l) ? l : refs[x.FromId] = []).Add(
                            new SessionReference(x.Kind, x.Key, x.Label));
            return
            [
                .. unique.Select(r => new SessionText(new NodeRef(NodeKinds.SessionSummary, r.Key), r.Label, r.OrgId,
                    json.GetValueOrDefault(r.AttrId),
                    r.AttrId, r.Revision, withReferences ? refs.GetValueOrDefault(r.Id) ?? [] : null))
            ];
        }, ct);
    }
}