using System.Reflection;
using System.Text.Json;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Persistence;
using AgentsHub.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph;

/// <summary>
/// The explorer's reads as of a past instant (D154): labels and liveness come from the change log, the current
/// organisation decides visibility. A task node moved out of a work organisation gets laxer, so its values of then
/// show only to a scope that sees the organisation they were written under. Reads only.
/// </summary>
public sealed partial class GraphService
{
    private const int MaxInstants = 20;

    private static readonly string NodeEntity = typeof(GraphNode).GetCustomAttribute<LogEntityAttribute>()!.Name;

    public Task<WalkSet> WalkAsOfAsync(WalkQuery q, DateTimeOffset at, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(q);
        ArgumentNullException.ThrowIfNull(q.Orgs);
        ValidNode(q.Start);
        if (q.Depth is < 1 or > MaxDepth)
            throw new RefusedException($"depth {q.Depth} is outside 1..{MaxDepth}");
        if (q.NodeLimit is < 1 or > MaxWalkNodes)
            throw new RefusedException($"node limit {q.NodeLimit} is outside 1..{MaxWalkNodes}");
        if (q.Rules is { Count: 0 })
            throw new RefusedException("an empty list of walk rules walks nothing; give none for every kind");
        foreach (var r in q.Rules ?? [])
        {
            ValidEdge(r.Kind, 1);
            if (!Enum.IsDefined(r.Direction))
                throw new RefusedException($"walk direction {r.Direction} is not one of WalkDirection");
        }

        var outKinds = q.Rules?.Where(r => r.Direction != WalkDirection.In).Select(r => r.Kind).Distinct().ToList();
        var inKinds = q.Rules?.Where(r => r.Direction != WalkDirection.Out).Select(r => r.Kind).Distinct().ToList();
        var visible = q.Orgs.ToList();
        var (limit, admit, hidden) = (q.NodeLimit, q.Admit, _hidden);
        return ReadAsync(async (db, c) =>
        {
            var start = await StartAtAsync(db, q.Start, visible, admit, at, c).ConfigureAwait(false);
            var seen = new HashSet<long> { start.Id };
            var frontier = new List<long> { start.Id };
            var walked = new List<WalkNodeView>();
            var capped = false;
            for (var level = 1; level <= q.Depth && frontier.Count > 0 && !capped; level++)
            {
                var ids = frontier.ToHashSet();
                // current organisation first, whatever the state now (nothing is deleted), then liveness at `at`
                var edges = await Sourced(db.Edges
                            .Where(e => visible.Contains(e.OrgId)
                                        && (((outKinds == null || outKinds.Contains(e.Kind)) && ids.Contains(e.FromId))
                                            || ((inKinds == null || inKinds.Contains(e.Kind)) &&
                                                ids.Contains(e.ToId)))),
                        hidden)
                    .OrderBy(e => e.Id).Select(e => new { e.Id, e.FromId, e.ToId, e.Kind }).ToListAsync(c)
                    .ConfigureAwait(false);
                var liveThen = await EdgesLiveAtAsync(db, [.. edges.Select(e => e.Id)], at, c).ConfigureAwait(false);
                var reached = new Dictionary<long, (long Via, long Edge)>();
                foreach (var e in edges.Where(e => liveThen.Contains(e.Id)))
                {
                    if ((outKinds == null || outKinds.Contains(e.Kind)) && ids.Contains(e.FromId))
                        Offer(e.ToId, e.FromId, e.Id);
                    if ((inKinds == null || inKinds.Contains(e.Kind)) && ids.Contains(e.ToId))
                        Offer(e.FromId, e.ToId, e.Id);
                }

                // state at `at` and today's scope, then the admit filter, then the cut
                var slots = limit - walked.Count;
                var next = await AdmitLevelAsync(reached.Keys, slots, ids => NodesAtAsync(db, ids, visible, at, c),
                    n => n, admit, c).ConfigureAwait(false);
                capped = next.Count > slots;
                frontier = [.. next.Take(slots).Select(n => n.Id)];
                foreach (var n in next.Take(slots))
                {
                    seen.Add(n.Id);
                    walked.Add(new WalkNodeView(n, level, reached[n.Id].Edge));
                }

                void Offer(long node, long via, long edge)
                {
                    if (seen.Contains(node))
                        return;
                    if (!reached.TryGetValue(node, out var best) || (via, edge).CompareTo(best) < 0)
                        reached[node] = (via, edge);
                }
            }

            return new WalkSet(start, walked, capped);
        }, ct);
    }

    public Task<EdgePage> EdgesAmongAsOfAsync(IReadOnlyCollection<long> nodeIds, IReadOnlyList<string>? kinds,
        IReadOnlyCollection<long> orgs,
        IReadOnlyCollection<long> firstIds, int limit, DateTimeOffset at, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(nodeIds);
        ArgumentNullException.ThrowIfNull(orgs);
        ArgumentNullException.ThrowIfNull(firstIds);
        var ids = nodeIds.Distinct().ToList();
        if (ids.Count > MaxAmongNodes)
            throw new RefusedException($"edges among at most {MaxAmongNodes} nodes");
        if (limit is < 1 or > MaxAmongEdges)
            throw new RefusedException($"limit {limit} is outside 1..{MaxAmongEdges}");
        if (kinds is { Count: 0 })
            throw new RefusedException("an empty list of edge kinds finds nothing; give none for every kind");
        foreach (var k in kinds ?? [])
            ValidEdge(k, 1);
        var (wanted, visible, first, hidden) = (kinds?.ToList(), orgs.ToList(), firstIds.ToHashSet(), _hidden);
        return ReadAsync(async (db, c) =>
        {
            // nodes of the scope now, removed since or not
            var refs = await db.Nodes.Where(n => ids.Contains(n.Id) && visible.Contains(n.OrgId))
                .ToDictionaryAsync(n => n.Id, n => new NodeRef(n.Kind, n.Key), c).ConfigureAwait(false);
            var set = refs.Keys.ToList();
            var rows = await Sourced(db.Edges.Where(e =>
                    visible.Contains(e.OrgId) && set.Contains(e.FromId) && set.Contains(e.ToId)
                    && (wanted == null || wanted.Contains(e.Kind))), hidden)
                .OrderBy(e => e.Id).ToListAsync(c).ConfigureAwait(false);
            var liveThen = await EdgesLiveAtAsync(db, [.. rows.Select(e => e.Id)], at, c).ConfigureAwait(false);
            var among = rows.Where(e => liveThen.Contains(e.Id)).ToList();
            var page = among.Where(e => first.Contains(e.Id)).Concat(among.Where(e => !first.Contains(e.Id)))
                .Take(limit);
            return new EdgePage([.. page.Select(e => EdgeOf(e, refs))], among.Count);
        }, ct);
    }

    public Task<ChangeInstants> ChangeInstantsAsync(IReadOnlyCollection<long> nodeIds, IReadOnlyCollection<long> orgs,
        DateTimeOffset at, int limit,
        CancellationToken ct, IReadOnlyCollection<long>? shownNodes = null, long? start = null)
    {
        ArgumentNullException.ThrowIfNull(nodeIds);
        ArgumentNullException.ThrowIfNull(orgs);
        if (limit is < 1 or > MaxInstants)
            throw new RefusedException($"limit {limit} is outside 1..{MaxInstants}");
        var (ids, visible, hidden, shown) =
            (nodeIds.Distinct().ToList(), orgs.ToList(), _hidden, shownNodes?.ToHashSet());
        return ReadAsync(async (db, c) =>
        {
            var nodes = await db.Nodes.Where(n => ids.Contains(n.Id) && visible.Contains(n.OrgId)).Select(n => n.Id)
                .ToListAsync(c).ConfigureAwait(false);
            var edges = await Sourced(
                    db.Edges.Where(e =>
                        visible.Contains(e.OrgId) && nodes.Contains(e.FromId) && nodes.Contains(e.ToId)), hidden)
                .Select(e => new { e.Id, e.FromId, e.ToId }).ToListAsync(c).ConfigureAwait(false);
            var connection = (SqliteConnection)db.Database.GetDbConnection();
            var edgeRows = await RowsAsync(connection, EdgeEntity, [.. edges.Select(e => e.Id)], c)
                .ConfigureAwait(false);
            // a node's own rows count only from the first instant an edge of the set reaches it: earlier writes
            // change nothing drawn
            var rowsOf = shown is null ? nodes : [.. nodes.Where(shown.Contains)];
            // only rows written under a visible organisation: a task node placed out of a work one keeps its work rows
            var nodeRows = await RowsAsync(connection, NodeEntity, rowsOf, c, visible).ConfigureAwait(false);
            var reached = new Dictionary<long, long>();
            if (shown is not null)
            {
                var firstOf = edgeRows.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.Min(r => r.At));
                foreach (var e in edges.Where(e => firstOf.ContainsKey(e.Id)))
                    foreach (var n in new[] { e.FromId, e.ToId })
                        reached[n] = Math.Min(reached.GetValueOrDefault(n, long.MaxValue), firstOf[e.Id]);
                if (start is { } s)
                    reached[s] = long.MinValue;
            }

            var instants = edgeRows.Select(r => r.At)
                .Concat(nodeRows.Where(r => shown is null || r.At >= reached.GetValueOrDefault(r.Id, long.MaxValue))
                    .Select(r => r.At))
                .Distinct().ToList();
            var ms = at.ToUnixTimeMilliseconds();
            return new ChangeInstants(
                [
                    .. instants.Where(x => x < ms).OrderDescending().Take(limit)
                        .Select(DateTimeOffset.FromUnixTimeMilliseconds)
                ],
                [.. instants.Where(x => x > ms).Order().Take(limit).Select(DateTimeOffset.FromUnixTimeMilliseconds)]);
        }, ct);
    }

    public Task<IReadOnlyList<CitingEdge>> EdgesToAsOfAsync(IReadOnlyList<NodeRef> targets, string kind,
        DateTimeOffset at, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ValidEdge(kind, 1);
        return ReadAsync<IReadOnlyList<CitingEdge>>(async (db, c) =>
        {
            var result = new List<CitingEdge>();
            foreach (var byKind in targets.Distinct().GroupBy(t => t.Kind))
            {
                var keys = byKind.Select(t => t.Key).ToList();
                // every edge into the targets whatever its state now, then those live at `at`
                var rows = await (from to in db.Nodes
                                  where to.Kind == byKind.Key && keys.Contains(to.Key)
                                  join e in db.Edges on to.Id equals e.ToId
                                  where e.Kind == kind
                                  join src in db.Nodes on e.FromId equals src.Id
                                  orderby e.Id
                                  select new { e, src, to }).ToListAsync(c).ConfigureAwait(false);
                var liveThen = await EdgesLiveAtAsync(db, [.. rows.Select(x => x.e.Id)], at, c).ConfigureAwait(false);
                result.AddRange(rows.Where(x => liveThen.Contains(x.e.Id))
                    .Select(x => new CitingEdge(x.e.Id, View(x.src), View(x.to), x.e.Kind, x.e.Origin, x.e.SourcePath,
                        x.e.FingerprintSeen)));
            }

            return result;
        }, ct);
    }

    // change-log instants of the entities; migration rows and line- or revision-only updates are no instant of the map
    private static async Task<List<(long Id, long At)>> RowsAsync(SqliteConnection connection, string entity,
        List<long> ids, CancellationToken ct,
        List<long>? orgs = null)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
                          SELECT EntityId, At FROM log_Change
                          WHERE Entity = $entity AND EntityId IN (SELECT value FROM json_each($ids))
                            AND ($orgs IS NULL OR json_extract(After, '$.orgId') IN (SELECT value FROM json_each($orgs)))
                            AND Op <> $schema
                            AND NOT (Op = 'update' AND json_array_length(coalesce(Changed, '[]')) > 0
                              AND NOT EXISTS (SELECT 1 FROM json_each(Changed) WHERE json_extract(value, '$.f') NOT IN ('line', 'revision')))
                          """;
        // a migration logs every row of a table, and an edge whose line alone moved (D166): neither is a change
        cmd.Parameters.AddWithValue("$schema", LogSchemaSync.Op);
        cmd.Parameters.AddWithValue("$entity", entity);
        cmd.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(ids));
        cmd.Parameters.AddWithValue("$orgs", orgs is null ? DBNull.Value : JsonSerializer.Serialize(orgs));
        using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var rows = new List<(long, long)>();
        while (await r.ReadAsync(ct).ConfigureAwait(false))
            rows.Add((r.GetInt64(0), r.GetInt64(1)));
        return rows;
    }

    private static async Task<NodeView> StartAtAsync(GraphDbContext db, NodeRef r, List<long> visible,
        AdmitNodes? admit, DateTimeOffset at, CancellationToken ct)
    {
        // live or removed now: a node removed since may be the focus of a past picture
        var node = await db.Nodes.Where(n => n.Kind == r.Kind && n.Key == r.Key).OrderBy(n => n.Id)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (node is null && PathKeys.MatchesByCase(r.Key))
            node = (await AnyCaseAsync(db.Nodes.Where(n => n.Kind == r.Kind), [r.Key], ct).ConfigureAwait(false))
                .MinBy(n => n.Id);
        var then = node is null ? [] : await NodesAtAsync(db, [node.Id], visible, at, ct).ConfigureAwait(false);
        if (then.Count == 0 || !(await AdmittedAsync(then, admit, ct).ConfigureAwait(false)).Contains(then[0].Id))
            throw new NotFoundException($"node {r} does not exist");
        return then[0];
    }

    /// <summary>
    ///     Nodes alive at at, filtered by their organisation now, with the label and fingerprint of then where the
    ///     scope may see them.
    /// </summary>
    private static async Task<List<NodeView>> NodesAtAsync(GraphDbContext db, IEnumerable<long> ids, List<long> visible,
        DateTimeOffset at, CancellationToken ct)
    {
        var wanted = ids.ToList();
        if (wanted.Count == 0)
            return [];
        var rows = await db.Nodes.Where(n => wanted.Contains(n.Id)).ToListAsync(ct).ConfigureAwait(false);
        var states = await StatesAtAsync(db, NodeEntity, wanted, at, ct).ConfigureAwait(false);
        var views = new List<NodeView>();
        foreach (var n in rows)
        {
            if (!states.TryGetValue(n.Id, out var row))
                continue; // created after `at`
            var then = ChangeLogReader.Materialize<GraphNode>(db.Model, row.After);
            if (then.IsRemoved)
                continue;
            // a node raised since is hidden; values of then only when the scope also sees the organisation of then
            if (!visible.Contains(n.OrgId))
                continue;
            var (label, fingerprint, unresolved) = visible.Contains(then.OrgId)
                ? (then.Label, then.Fingerprint, then.IsUnresolved)
                : (n.Key, n.Fingerprint, n.IsUnresolved);
            views.Add(new NodeView(n.Id, new NodeRef(n.Kind, n.Key), label, n.OrgId, fingerprint, unresolved));
        }

        return views;
    }

    private static async Task<HashSet<long>> EdgesLiveAtAsync(GraphDbContext db, IReadOnlyList<long> edgeIds,
        DateTimeOffset at, CancellationToken ct)
    {
        var states = await StatesAtAsync(db, EdgeEntity, edgeIds, at, ct).ConfigureAwait(false);
        return
        [
            .. states.Where(s => !ChangeLogReader.Materialize<GraphEdge>(db.Model, s.Value.After).IsRemoved)
                .Select(s => s.Key)
        ];
    }

    private static async Task<Dictionary<long, ChangeRow>> StatesAtAsync(GraphDbContext db, string entity,
        IReadOnlyList<long> ids, DateTimeOffset at,
        CancellationToken ct)
    {
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        var states = new Dictionary<long, ChangeRow>();
        foreach (var chunk in ids.Distinct().Chunk(ChangeLogReader.MaxStatesAt))
            foreach (var (id, row) in await ChangeLogReader.StatesAtAsync(connection, entity, chunk, at, ct)
                         .ConfigureAwait(false))
                states[id] = row;
        return states;
    }
}