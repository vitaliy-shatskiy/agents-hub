using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Persistence;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph;

public sealed partial class GraphService
{
    public Task<EdgeDiff> ReplaceEdgesAsync(long orgId, string origin, string sourcePath,
        IReadOnlyList<EdgeDraft> edges, ChangeContext ctx,
        CancellationToken ct, IReadOnlyList<NodeDraft>? nodes = null)
    {
        return ReplaceEdgesAsync(orgId, origin, sourcePath, edges, nodes, null, ctx, ct);
    }

    public async Task<EdgeDiff> ReplaceEdgesAsync(long orgId, string origin, string sourcePath,
        IReadOnlyList<EdgeDraft> edges, IReadOnlyList<NodeDraft>? nodes,
        IReadOnlyList<NodeAttrDraft>? attrs, ChangeContext ctx, CancellationToken ct)
    {
        var slot = Prepare(new EdgeSlot(orgId, origin, sourcePath, edges, nodes, attrs));
        var work = await WorkOrgsAsync(orgId, ct).ConfigureAwait(false);
        return await WriteAsync(ctx, (db, _, c) => ReplaceSlotAsync(db, slot, work, c), ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<EdgeDiff>> ReplaceEdgesManyAsync(IReadOnlyList<EdgeSlot> slots, ChangeContext ctx,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(slots);
        var prepared = slots.Select(Prepare).ToList();
        if (prepared.Count == 0)
            return [];
        var work = new Dictionary<long, HashSet<long>>();
        foreach (var org in slots.Select(s => s.OrgId).Distinct())
            work[org] = await WorkOrgsAsync(org, ct).ConfigureAwait(false);
        return await WriteAsync<IReadOnlyList<EdgeDiff>>(ctx, async (db, _, c) =>
        {
            var diffs = new List<EdgeDiff>(prepared.Count);
            foreach (var slot in prepared)
            {
                diffs.Add(await ReplaceSlotAsync(db, slot, work[slot.Slot.OrgId], c).ConfigureAwait(false));
                // the tracker must not grow with the pass
                db.ChangeTracker.Clear();
            }

            return diffs;
        }, ct).ConfigureAwait(false);
    }

    private static void ValidEdges(IReadOnlyList<EdgeDraft> edges)
    {
        ArgumentNullException.ThrowIfNull(edges);
        foreach (var e in edges)
        {
            ValidNode(e.From);
            ValidNode(e.To);
            ValidEdge(e.Kind, e.Confidence);
        }
    }

    private static PreparedSlot Prepare(EdgeSlot slot)
    {
        var (origin, sourcePath, edges, nodes, attrs) =
            (slot.Origin, slot.SourcePath, slot.Edges, slot.Nodes, slot.Attrs);
        var opinions = (nodes ?? []).Where(n =>
            !string.Equals(n.Label, n.Ref.Key, StringComparison.Ordinal) || n.IsUnresolved is not null).ToList();
        foreach (var n in opinions)
            ValidNode(n.Ref);
        ValidParserOrigin(origin);
        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new RefusedException("a parsed edge needs its source path");
        ValidEdges(edges);

        // checked before anything is written: a slot is refused whole
        var edgeAttrs = new Dictionary<(NodeRef From, string Kind, NodeRef To), string?>();
        foreach (var e in edges)
        {
            var canonical = e.Attrs is null
                ? null
                : AttrJson.Capped(e.Attrs, AttrJson.MaxEdgeBytes,
                    $"{sourcePath}: the attributes of edge {e.From} -{e.Kind}-> {e.To}");
            if (!edgeAttrs.TryAdd((e.From, e.Kind, e.To), canonical) &&
                !string.Equals(edgeAttrs[(e.From, e.Kind, e.To)], canonical, StringComparison.Ordinal))
                throw new RefusedException(
                    $"{sourcePath}: two drafts of edge {e.From} -{e.Kind}-> {e.To} carry different attributes; the parser merges them into one draft");
        }

        var nodeAttrs = attrs is null ? null : new Dictionary<NodeRef, (string Json, int? Line)>();
        foreach (var a in attrs ?? [])
        {
            ValidNode(a.Node);
            if (!nodeAttrs!.TryAdd(a.Node,
                    (AttrJson.Capped(a.Json, AttrJson.MaxNodeBytes, $"{sourcePath}: the attributes of node {a.Node}"),
                        a.Line)))
                throw new RefusedException(
                    $"{sourcePath}: two attribute drafts of node {a.Node}; a slot holds one row per node");
        }

        return new PreparedSlot(slot, opinions, edgeAttrs, nodeAttrs);
    }

    private static async Task<EdgeDiff> ReplaceSlotAsync(GraphDbContext db, PreparedSlot p, HashSet<long> work,
        CancellationToken c)
    {
        var (orgId, origin, sourcePath, edges) = (p.Slot.OrgId, p.Slot.Origin, p.Slot.SourcePath, p.Slot.Edges);
        var (opinions, nodeAttrs) = (p.Opinions, p.NodeAttrs);
        // labels equal keys here (no opinion); the parser's own node drafts come first and win
        var drafts = opinions.DistinctBy(n => n.Ref).ToList();
        var known = drafts.Select(d => d.Ref).ToHashSet();
        drafts.AddRange(edges.SelectMany(e => new[] { e.From, e.To }).Concat(nodeAttrs?.Keys.AsEnumerable() ?? [])
            .Distinct().Where(known.Add).Select(r => new NodeDraft(r, r.Key)));
        var byRef = await UpsertAsync(db, orgId, drafts, work, false, c).ConfigureAwait(false);
        var reclassed = await MoveNamedAsync(db, orgId, origin, sourcePath, byRef, drafts, work, c)
            .ConfigureAwait(false);
        var wanted = new Dictionary<(long From, long To, string Kind), EdgeDraft>();
        foreach (var e in edges)
            wanted.TryAdd((byRef[e.From].Id, byRef[e.To].Id, e.Kind), e);
        var byId = byRef.Values.ToDictionary(n => n.Id);
        var mine = await SlotEdgesAsync(db, origin, sourcePath, c).ConfigureAwait(false);
        var tally = new EdgeTally { Reclassed = reclassed };
        foreach (var edge in mine.Where(x => !x.IsRemoved))
            if (wanted.Remove((edge.FromId, edge.ToId, edge.Kind), out var draft))
            {
                Keep(edge, draft, p, (byId, work), tally);
            }
            else
            {
                edge.IsRemoved = true;
                tally.Removed++;
            }

        var added = AddWanted(db, wanted, mine, p, byId, work);
        var nodeAttrsChanged = nodeAttrs is null
            ? 0
            : await ReplaceAttrsAsync(db, orgId, origin, sourcePath, nodeAttrs, byRef, work, c).ConfigureAwait(false);
        await db.SaveChangesAsync(c).ConfigureAwait(false);
        // read back with the revisions the save assigned
        var rows = await db.NodeAttrs.Where(x => x.Origin == origin && x.SourcePath == sourcePath && !x.IsRemoved)
            .Select(x => new AttrStamp(x.Id, x.Revision, x.Origin, x.SourcePath)).ToListAsync(c).ConfigureAwait(false);
        // every row of the slot is spelled sourcePath by now
        var live = await db.Edges.Where(x => x.Origin == origin && x.SourcePath == sourcePath && !x.IsRemoved)
            .Select(x => new GraphEdge { Id = x.Id, Confidence = x.Confidence, Line = x.Line, Attrs = x.Attrs })
            .ToListAsync(c).ConfigureAwait(false);
        return new EdgeDiff(added, tally.Removed, tally.Unchanged, tally.AttrsChanged)
        { Stamp = Stamp(live, rows), NodeAttrsChanged = nodeAttrsChanged, Reclassed = tally.Reclassed };
    }

    /// <summary>The slot's stored edges, removed ones included, under any casing of its path.</summary>
    private static async Task<List<GraphEdge>> SlotEdgesAsync(GraphDbContext db, string origin, string sourcePath,
        CancellationToken c)
    {
        var mine = await db.Edges.Where(x => x.Origin == origin && x.SourcePath == sourcePath).ToListAsync(c)
            .ConfigureAwait(false);
        if (!PathKeys.MatchesByCase(sourcePath))
            return mine;
        // the same file under another casing: AnyCase is a superset narrowed here; the exactly spelled edges win
        var exact = mine.Select(x => x.Id).ToHashSet();
        var pattern = AnyCase(sourcePath);
        var other = await db.Edges.Where(x => x.Origin == origin && EF.Functions.Like(x.SourcePath!, pattern, "\\"))
            .OrderBy(x => x.Id).ToListAsync(c).ConfigureAwait(false);
        mine.AddRange(other.Where(x =>
            !exact.Contains(x.Id) && string.Equals(x.SourcePath, sourcePath, StringComparison.OrdinalIgnoreCase)));
        return mine;
    }

    private static void Keep(GraphEdge edge, EdgeDraft draft, PreparedSlot p,
        (Dictionary<long, GraphNode> ById, HashSet<long> Work) nodes, EdgeTally tally)
    {
        var (orgId, sourcePath) = (p.Slot.OrgId, p.Slot.SourcePath);
        if (!string.Equals(edge.SourcePath, sourcePath, StringComparison.Ordinal))
            edge.SourcePath = sourcePath; // re-spelled, never duplicated
        // FingerprintSeen stays: freshness compares against it (D95)
        if (Math.Abs(edge.Confidence - draft.Confidence) > double.Epsilon)
            edge.Confidence = draft.Confidence;
        // never the stored organisation: a slot that moved takes its edges along
        var org = Stricter(orgId,
            Stricter(nodes.ById[edge.FromId].OrgId, nodes.ById[edge.ToId].OrgId, nodes.Work), nodes.Work);
        if (edge.OrgId != org)
        {
            edge.OrgId = org;
            tally.Reclassed++;
        }

        edge.SlotOrgId = orgId;
        // a moved line is no change of the edge (D166); changed attributes are (D165)
        if (edge.Line != draft.Line)
            edge.Line = draft.Line;
        var canonical = p.EdgeAttrs[(draft.From, draft.Kind, draft.To)];
        if (string.Equals(edge.Attrs, canonical, StringComparison.Ordinal))
        {
            tally.Unchanged++;
            return;
        }

        edge.Attrs = canonical;
        tally.AttrsChanged++;
    }

    private static int AddWanted(GraphDbContext db, Dictionary<(long From, long To, string Kind), EdgeDraft> wanted,
        List<GraphEdge> mine, PreparedSlot p, Dictionary<long, GraphNode> byId, HashSet<long> work)
    {
        var (orgId, origin, sourcePath) = (p.Slot.OrgId, p.Slot.Origin, p.Slot.SourcePath);
        var tombstones = mine.Where(x => x.IsRemoved).GroupBy(x => (x.FromId, x.ToId, x.Kind))
            .ToDictionary(g => g.Key, g => g.MaxBy(x => x.Id)!);
        foreach (var ((from, to, kind), draft) in wanted)
            db.Edges.Add(new GraphEdge
            {
                OrgId = Stricter(orgId, Stricter(byId[from].OrgId, byId[to].OrgId, work), work),
                SlotOrgId = orgId,
                FromId = from,
                ToId = to,
                Kind = kind,
                Origin = origin,
                SourcePath = sourcePath,
                Confidence = draft.Confidence,
                Line = draft.Line,
                Attrs = p.EdgeAttrs[(draft.From, draft.Kind, draft.To)],
                // a returning edge keeps its baseline, so a change while it was gone still counts
                FingerprintSeen = tombstones.TryGetValue((from, to, kind), out var old)
                    ? old.FingerprintSeen
                    : byId[to].Fingerprint
            });
        return wanted.Count;
    }

    private sealed class EdgeTally
    {
        public int Removed { get; set; }
        public int Unchanged { get; set; }
        public int AttrsChanged { get; set; }
        public int Reclassed { get; set; }
    }

    private sealed record PreparedSlot(
        EdgeSlot Slot,
        List<NodeDraft> Opinions,
        Dictionary<(NodeRef From, string Kind, NodeRef To), string?> EdgeAttrs,
        Dictionary<NodeRef, (string Json, int? Line)>? NodeAttrs);
}
