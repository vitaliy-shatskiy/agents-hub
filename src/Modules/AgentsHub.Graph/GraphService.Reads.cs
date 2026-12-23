using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Persistence;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph;

public sealed partial class GraphService
{
    public Task<IReadOnlySet<string>> WithEdgeOutAsync(string nodeKind, IReadOnlyCollection<string> keys,
        string edgeKind, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ValidEdge(edgeKind, 1);
        var list = keys.Distinct(StringComparer.Ordinal).ToList();
        if (list.Count == 0)
            return Task.FromResult<IReadOnlySet<string>>(new HashSet<string>(StringComparer.Ordinal));
        var hidden = _hidden;
        return ReadAsync<IReadOnlySet<string>>(async (db, c) =>
        {
            var edges = Sourced(db.Edges.Where(e => !e.IsRemoved && e.Kind == edgeKind), hidden);
            return (await db.Nodes.Where(n => n.Kind == nodeKind && list.Contains(n.Key) && !n.IsRemoved
                                              && edges.Any(e =>
                                                  e.FromId == n.Id &&
                                                  db.Nodes.Any(t => t.Id == e.ToId && !t.IsRemoved)))
                .Select(n => n.Key).ToListAsync(c).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
        }, ct);
    }

    public Task<IReadOnlyList<CitingEdge>> EdgesToAsync(IReadOnlyList<NodeRef> targets, string kind,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ValidEdge(kind, 1);
        return ReadAsync<IReadOnlyList<CitingEdge>>(async (db, c) =>
        {
            var result = new List<CitingEdge>();
            foreach (var byKind in targets.Distinct().GroupBy(t => t.Kind, StringComparer.Ordinal))
            {
                var keys = byKind.Select(t => t.Key).ToList();
                var rows = await (from to in db.Nodes
                                  where to.Kind == byKind.Key && keys.Contains(to.Key) && !to.IsRemoved
                                  join e in db.Edges on to.Id equals e.ToId
                                  where e.Kind == kind && !e.IsRemoved
                                  join src in db.Nodes on e.FromId equals src.Id
                                  where !src.IsRemoved
                                  orderby e.Id
                                  select new { e, src, to }).ToListAsync(c).ConfigureAwait(false);
                result.AddRange(rows.Select(x => new CitingEdge(x.e.Id, View(x.src), View(x.to), x.e.Kind, x.e.Origin,
                    x.e.SourcePath, x.e.FingerprintSeen)));
            }

            return result;
        }, ct);
    }

    public Task<IReadOnlyList<NodeMatch>> FindNodesAsync(string text, int limit, IReadOnlyCollection<long> orgs,
        CancellationToken ct, string? kind = null,
        AdmitNodes? admit = null, IReadOnlyCollection<string>? origins = null,
        IReadOnlyCollection<string>? nodeKinds = null)
    {
        return FindNodesCoreAsync(text, limit, orgs, kind, admit, origins, nodeKinds, NoNarrowing, ct);
    }

    public Task<IReadOnlyList<NodeMatch>> FindNodesNarrowedAsync(string text, int limit, IReadOnlyCollection<long> orgs,
        IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds, IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds,
        CancellationToken ct, string? kind = null,
        AdmitNodes? admit = null)
    {
        return FindNodesCoreAsync(text, limit, orgs, kind, admit,
            origins ?? throw new ArgumentNullException(nameof(origins)), nodeKinds, originKinds, ct);
    }

    public Task<NodePage> AdjacentAsync(long nodeId, string kind, bool outgoing, IReadOnlyCollection<long> orgs,
        int limit, CancellationToken ct,
        AdmitNodes? admit = null)
    {
        return AdjacentOfAsync(nodeId, kind, outgoing, null, orgs, limit, admit, ct);
    }

    public Task<NodePage> AdjacentOfKindAsync(long nodeId, string kind, bool outgoing, string nodeKind,
        IReadOnlyCollection<long> orgs, int limit, CancellationToken ct,
        AdmitNodes? admit = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(nodeKind);
        return AdjacentOfAsync(nodeId, kind, outgoing, nodeKind, orgs, limit, admit, ct);
    }

    public Task<NodeStep> StepAsync(IReadOnlyCollection<long> from, string kind, IReadOnlyCollection<long> seen,
        IReadOnlyCollection<long> orgs, int limit,
        CancellationToken ct, AdmitNodes? admit = null)
    {
        var hidden = _hidden;
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(seen);
        ArgumentNullException.ThrowIfNull(orgs);
        ValidEdge(kind, 1);
        ValidLimit(limit);
        if (from.Count > MaxLimit || seen.Count > MaxWalk)
            throw new RefusedException($"a step leaves at most {MaxLimit} nodes and knows at most {MaxWalk}");
        var (sources, known, visible) = (from.ToList(), seen.ToList(), orgs.ToList());
        return ReadAsync(async (db, c) =>
        {
            var edges = Sourced(db.Edges, hidden).Where(e =>
                e.Kind == kind && !e.IsRemoved && visible.Contains(e.OrgId) && sources.Contains(e.FromId));
            var nodes = db.Nodes.Where(n =>
                !n.IsRemoved && visible.Contains(n.OrgId) && !known.Contains(n.Id) && edges.Any(e => e.ToId == n.Id));
            nodes = await AdmittedOnlyAsync(nodes, admit, c).ConfigureAwait(false);
            var total = await nodes.CountAsync(c).ConfigureAwait(false);
            var rows = await nodes.OrderBy(n => n.Key).ThenBy(n => n.Kind).Take(limit).ToListAsync(c)
                .ConfigureAwait(false);
            var ids = rows.Select(n => n.Id).ToList();
            // two reads, whatever the level's size
            var first = await edges.Where(e => ids.Contains(e.ToId)).GroupBy(e => e.ToId)
                .Select(g => new { To = g.Key, Edge = g.Min(e => e.Id) })
                .ToDictionaryAsync(x => x.To, x => x.Edge, c).ConfigureAwait(false);
            var firstIds = first.Values.ToList();
            var via = await db.Edges.Where(e => firstIds.Contains(e.Id)).Select(e => new { e.Id, e.FromId })
                .ToDictionaryAsync(x => x.Id, x => x.FromId, c).ConfigureAwait(false);
            return new NodeStep([.. rows.Select(n => new ReachedNode(View(n), via[first[n.Id]]))], total);
        }, ct);
    }

    public Task<CitationPage> CitationsAsync(FileSet files, string targetKind, IReadOnlyCollection<long> orgs,
        int limit, CancellationToken ct,
        AdmitNodes? admit = null)
    {
        var hidden = _hidden;
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(orgs);
        ValidNode(new NodeRef(targetKind, targetKind));
        ValidLimit(limit);
        var visible = orgs.ToList();
        return ReadAsync(async (db, c) =>
        {
            var sources = db.Nodes.Where(n => n.Kind == NodeKinds.File && !n.IsRemoved && visible.Contains(n.OrgId));
            if (files.NodeId is { } one)
            {
                sources = sources.Where(n => n.Id == one);
            }
            else if (files.ImplementingId is { } thing)
            {
                var implementing = Sourced(db.Edges, hidden);
                sources = sources.Where(n => implementing.Any(e =>
                    e.FromId == n.Id && e.ToId == thing && e.Kind == EdgeKinds.Implements && !e.IsRemoved
                    && visible.Contains(e.OrgId)));
            }
            else
            {
                var prefix = files.Directory!.TrimEnd('/') + "/";
                var like = Like(prefix) + "%";
                // SQLite LIKE ignores ASCII case, as Windows path keys compare; elsewhere the key must start exactly so
                sources = sources.Where(n => EF.Functions.Like(n.Key, like, "\\"));
                if (!PathKeys.IgnoreCase)
                    sources = sources.Where(n => n.Key.Substring(0, prefix.Length) == prefix);
            }

            // a refused file is not counted and its citations are not read
            sources = await AdmittedOnlyAsync(sources, admit, c).ConfigureAwait(false);
            var count = await sources.CountAsync(c).ConfigureAwait(false);
            var cited = from f in sources
                        join e in Sourced(db.Edges, hidden) on f.Id equals e.FromId
                        where e.Kind == EdgeKinds.Cites && !e.IsRemoved && visible.Contains(e.OrgId)
                        join t in db.Nodes on e.ToId equals t.Id
                        where t.Kind == targetKind && !t.IsRemoved && visible.Contains(t.OrgId)
                        select new { t.Id, t.Key, FileId = f.Id, FileKey = f.Key };
            var groups = cited.GroupBy(x => new { x.Id, x.Key })
                .Select(g => new
                {
                    g.Key.Id, g.Key.Key, Files = g.Select(x => x.FileId).Distinct().Count(),
                    First = g.Min(x => x.FileKey)
                });
            var total = await groups.CountAsync(c).ConfigureAwait(false);
            var top = await groups.OrderByDescending(g => g.Files).ThenBy(g => g.Key.Length).ThenBy(g => g.Key)
                .Take(limit).ToListAsync(c).ConfigureAwait(false);
            var ids = top.Select(g => g.Id).ToList();
            var targets = await db.Nodes.Where(n => ids.Contains(n.Id)).ToDictionaryAsync(n => n.Id, c)
                .ConfigureAwait(false);
            return new CitationPage(count, [.. top.Select(g => new CitedNode(View(targets[g.Id]), g.Files, g.First!))],
                total);
        }, ct);
    }

    public Task<IReadOnlyList<NodeView>> CitedNodesAsync(IReadOnlyList<string> kinds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        var wanted = kinds.ToList();
        return ReadAsync<IReadOnlyList<NodeView>>(async (db, c) =>
        {
            var cited = db.Edges.Where(e => e.Kind == EdgeKinds.Cites && !e.IsRemoved).Select(e => e.ToId);
            var nodes = await db.Nodes.Where(n => wanted.Contains(n.Kind) && !n.IsRemoved && cited.Contains(n.Id))
                .OrderBy(n => n.Id)
                .ToListAsync(c).ConfigureAwait(false);
            return [.. nodes.Select(View)];
        }, ct);
    }

    public Task<IReadOnlyList<NodeView>> CitedNodesAsync(IReadOnlyList<NodeRef> among, bool ignoreCase,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(among);
        if (among.Count == 0)
            return Task.FromResult<IReadOnlyList<NodeView>>([]);
        return ReadAsync<IReadOnlyList<NodeView>>(async (db, c) =>
        {
            var cited = db.Edges.Where(e => e.Kind == EdgeKinds.Cites && !e.IsRemoved).Select(e => e.ToId);
            var result = new List<GraphNode>();
            foreach (var byKind in among.Distinct().GroupBy(r => r.Kind, StringComparer.Ordinal))
            {
                var keys = byKind.Select(r => r.Key).Distinct(StringComparer.Ordinal).ToList();
                var q = db.Nodes.Where(n => n.Kind == byKind.Key && !n.IsRemoved && cited.Contains(n.Id));
                result.AddRange(ignoreCase
                    ? await AnyCaseAsync(q, keys, c).ConfigureAwait(false)
                    : await q.Where(n => keys.Contains(n.Key)).ToListAsync(c).ConfigureAwait(false));
            }

            return [.. result.OrderBy(n => n.Id).Select(View)];
        }, ct);
    }

    public Task<IReadOnlyList<NodeView>> NodesOfKindAsync(string kind, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        return ReadAsync<IReadOnlyList<NodeView>>(async (db, c) =>
        [
            .. (await db.Nodes.Where(n => n.Kind == kind && !n.IsRemoved).OrderBy(n => n.Id).ToListAsync(c)
                .ConfigureAwait(false)).Select(View)
        ], ct);
    }

    public Task<IReadOnlyList<NodeView>> NewestNodesAsync(string kind, IReadOnlyCollection<long> orgs, long? belowId,
        int limit, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentNullException.ThrowIfNull(orgs);
        ValidLimit(limit);
        var visible = orgs.ToList();
        return ReadAsync<IReadOnlyList<NodeView>>(async (db, c) =>
        [
            .. (await NewestNodes(db, kind, visible, belowId, limit).ToListAsync(c).ConfigureAwait(false)).Select(View)
        ], ct);
    }

    /// <summary>The query of <see cref="NewestNodesAsync" />, apart so that a test can ask for its plan.</summary>
    internal static IQueryable<GraphNode> NewestNodes(GraphDbContext db, string kind, List<long> visible, long? belowId,
        int limit)
    {
        var nodes = db.Nodes.AsNoTracking().Where(n => n.Kind == kind && !n.IsRemoved && visible.Contains(n.OrgId));
        if (belowId is { } below)
            nodes = nodes.Where(n => n.Id < below);
        return nodes.OrderByDescending(n => n.Id).Take(limit);
    }

    public Task<IReadOnlyList<CitingEdge>> DriftedEdgesAsync(string kind, CancellationToken ct)
    {
        ValidEdge(kind, 1);
        const string gone = Fingerprints.SeenGone;
        return ReadAsync<IReadOnlyList<CitingEdge>>(async (db, c) =>
        {
            var rows = await (from e in db.Edges
                              where e.Kind == kind && !e.IsRemoved
                              join to in db.Nodes on e.ToId equals to.Id
                              where !to.IsRemoved
                              join src in db.Nodes on e.FromId equals src.Id
                              where !src.IsRemoved
                                    && ((to.Fingerprint != null && (e.FingerprintSeen == null || e.FingerprintSeen != to.Fingerprint))
                                        || (to.Fingerprint == null && e.FingerprintSeen != null && e.FingerprintSeen != gone))
                              orderby e.Id
                              select new { e, src, to }).ToListAsync(c).ConfigureAwait(false);
            return
            [
                .. rows.Select(x => new CitingEdge(x.e.Id, View(x.src), View(x.to), x.e.Kind, x.e.Origin,
                    x.e.SourcePath, x.e.FingerprintSeen))
            ];
        }, ct);
    }

    public Task<int> RecordSeenAsync(IReadOnlyList<CitingEdge> compared, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(compared);
        if (compared.Count == 0)
            return Task.FromResult(0);
        var byId = compared.GroupBy(x => x.EdgeId).ToDictionary(g => g.Key, g => g.First());
        var ids = byId.Keys.ToList();
        return WriteAsync(ctx, async (db, _, c) =>
        {
            var changed = 0;
            foreach (var e in await db.Edges.Where(e => ids.Contains(e.Id) && !e.IsRemoved).ToListAsync(c)
                         .ConfigureAwait(false))
            {
                var seen = byId[e.Id];
                if (!string.Equals(e.FingerprintSeen, seen.FingerprintSeen, StringComparison.Ordinal))
                    continue; // changed since the caller compared: the next comparison sees the new value
                var next = seen.To.Fingerprint ?? (e.FingerprintSeen is null ? null : Fingerprints.SeenGone);
                if (string.Equals(e.FingerprintSeen, next, StringComparison.Ordinal))
                    continue;
                e.FingerprintSeen = next;
                changed++;
            }

            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return changed;
        }, ct);
    }

    private Task<IReadOnlyList<NodeMatch>> FindNodesCoreAsync(string text, int limit, IReadOnlyCollection<long> orgs,
        string? kind, AdmitNodes? admit,
        IReadOnlyCollection<string>? origins, IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds,
        CancellationToken ct)
    {
        var narrow = NarrowArgs(originKinds);
        if (admit is not null)
            return FindAdmittedAsync(text, limit, orgs, kind, admit, origins, nodeKinds, narrow, ct);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(orgs);
        if (kind is not null)
            ValidNode(new NodeRef(kind, text));
        ValidLimit(limit);
        var visible = orgs.ToList();
        var wanted = origins?.Distinct(StringComparer.Ordinal).ToList();
        var kinds = nodeKinds?.Distinct(StringComparer.Ordinal).ToList();
        var exact = Like(text.Trim());
        // SQLite LIKE ignores ASCII case: an equal key, or one ending with the text right after a separator
        string[] ends = ["%/" + exact, "%@" + exact, "%:" + exact, "%." + exact, "% " + exact];
        var hidden = _hidden;
        return ReadAsync<IReadOnlyList<NodeMatch>>(async (db, c) =>
        {
            // the origin filter is inside the query, before the limit
            var nodes = OfOrigins(db,
                db.Nodes.Where(n => !n.IsRemoved && visible.Contains(n.OrgId) && (kind == null || n.Kind == kind)),
                wanted, kinds, visible, hidden,
                narrow);
            var byKey = await nodes.Where(n => EF.Functions.Like(n.Key, exact, "\\") ||
                                               EF.Functions.Like(n.Key, ends[0], "\\")
                                               || EF.Functions.Like(n.Key, ends[1], "\\") ||
                                               EF.Functions.Like(n.Key, ends[2], "\\") ||
                                               EF.Functions.Like(n.Key, ends[3], "\\")
                                               || EF.Functions.Like(n.Key, ends[4], "\\"))
                .OrderBy(n => n.Kind).ThenBy(n => n.Key).Take(limit).ToListAsync(c).ConfigureAwait(false);
            var found = byKey.Select(n => n.Id).ToList();
            var byLabel = byKey.Count == limit
                ? []
                : await nodes.Where(n => !found.Contains(n.Id) && EF.Functions.Like(n.Label, exact, "\\"))
                    .OrderBy(n => n.Kind).ThenBy(n => n.Key).Take(limit - byKey.Count).ToListAsync(c)
                    .ConfigureAwait(false);
            return
            [
                .. byKey.Select(n => new NodeMatch(View(n), true)),
                .. byLabel.Select(n => new NodeMatch(View(n), false))
            ];
        }, ct);
    }

    private Task<NodePage> AdjacentOfAsync(long nodeId, string kind, bool outgoing, string? nodeKind,
        IReadOnlyCollection<long> orgs, int limit, AdmitNodes? admit,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(orgs);
        ValidEdge(kind, 1);
        ValidLimit(limit);
        var visible = orgs.ToList();
        var hidden = _hidden;
        return ReadAsync(async (db, c) =>
        {
            var edges = Sourced(db.Edges, hidden)
                .Where(e => e.Kind == kind && !e.IsRemoved && visible.Contains(e.OrgId));
            var nodes = db.Nodes.Where(n =>
                !n.IsRemoved && visible.Contains(n.OrgId) && (nodeKind == null || n.Kind == nodeKind));
            nodes = outgoing
                ? nodes.Where(n => edges.Any(e => e.FromId == nodeId && e.ToId == n.Id))
                : nodes.Where(n => edges.Any(e => e.ToId == nodeId && e.FromId == n.Id));
            nodes = await AdmittedOnlyAsync(nodes, admit, c).ConfigureAwait(false);
            var total = await nodes.CountAsync(c).ConfigureAwait(false);
            var rows = await nodes.OrderBy(n => n.Key).ThenBy(n => n.Kind).Take(limit).ToListAsync(c)
                .ConfigureAwait(false);
            return new NodePage([.. rows.Select(View)], total);
        }, ct);
    }
}
