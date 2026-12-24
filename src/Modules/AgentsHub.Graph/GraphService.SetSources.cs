using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Persistence;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Graph;

public sealed partial class GraphService
{
    public Task<IReadOnlyList<IReadOnlyList<string>>> TasksTouchingAsync(IReadOnlyList<string> directories,
        IReadOnlyCollection<long> orgs, CancellationToken ct,
        AdmitNodes? admit = null)
    {
        var hidden = _hidden;
        ArgumentNullException.ThrowIfNull(directories);
        ArgumentNullException.ThrowIfNull(orgs);
        if (directories.Count > MaxTouchDirectories)
            throw new RefusedException($"at most {MaxTouchDirectories} directories");
        if (directories.Any(string.IsNullOrWhiteSpace))
            throw new RefusedException("a directory needs a path");
        var visible = orgs.Distinct().ToList();
        return ReadAsync<IReadOnlyList<IReadOnlyList<string>>>(async (db, c) =>
        {
            var result = new List<IReadOnlyList<string>>(directories.Count);
            foreach (var directory in directories)
                result.Add(await TasksTouchingOneAsync(db, directory, visible, hidden, admit, c).ConfigureAwait(false));
            return result;
        }, ct);
    }

    /// <summary>Sorted keys of the tasks whose edges touch a file under directory.</summary>
    private static async Task<IReadOnlyList<string>> TasksTouchingOneAsync(GraphDbContext db, string directory,
        List<long> visible, SourceFilter? hidden, AdmitNodes? admit, CancellationToken c)
    {
        // case as FileSet.Under matches it
        var prefix = directory.Trim().TrimEnd('/') + "/";
        var like = Like(prefix) + "%";
        var files = db.Nodes.Where(n =>
            n.Kind == NodeKinds.File && !n.IsRemoved && visible.Contains(n.OrgId) &&
            EF.Functions.Like(n.Key, like, "\\"));
        if (!PathKeys.IgnoreCase)
            files = files.Where(n => n.Key.Substring(0, prefix.Length) == prefix);
        var edges = Sourced(db.Edges, hidden).Where(e =>
            !e.IsRemoved && TouchKinds.Contains(e.Kind) && visible.Contains(e.OrgId));
        var tasks = db.Nodes.Where(t => t.Kind == NodeKinds.Task && !t.IsRemoved && visible.Contains(t.OrgId));
        if (admit is not null)
        {
            // a refused file touches nothing
            var touched = (await files
                    .Where(f => edges.Any(e =>
                        (e.FromId == f.Id && tasks.Any(t => t.Id == e.ToId)) ||
                        (e.ToId == f.Id && tasks.Any(t => t.Id == e.FromId))))
                    .Select(f => new { f.Id, f.Kind, f.Key, f.OrgId }).ToListAsync(c).ConfigureAwait(false))
                .Select(f => new NodeView(f.Id, new NodeRef(f.Kind, f.Key), f.Key, f.OrgId, null, false))
                .ToList();
            var admitted = (await AdmittedAsync(touched, admit, c).ConfigureAwait(false)).ToList();
            files = files.Where(f => admitted.Contains(f.Id));
        }

        var keys = await tasks
            .Where(t => edges.Any(e =>
                (e.FromId == t.Id && files.Any(f => f.Id == e.ToId)) ||
                (e.ToId == t.Id && files.Any(f => f.Id == e.FromId))))
            .Select(t => t.Key).ToListAsync(c).ConfigureAwait(false);
        return [.. keys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    public Task<IReadOnlyDictionary<long, IReadOnlyList<GraphNodeAttrView>>> NodeAttrsAsync(
        IReadOnlyCollection<long> nodeIds, IReadOnlyCollection<string> origins,
        IReadOnlyCollection<long> orgs, DateTimeOffset? at, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(nodeIds);
        ArgumentNullException.ThrowIfNull(origins);
        ArgumentNullException.ThrowIfNull(orgs);
        var (ids, wanted, visible) = (nodeIds.Distinct().ToList(), origins.Distinct(StringComparer.Ordinal).ToList(),
            orgs.Distinct().ToList());
        if (ids.Count > MaxSetNodes)
            throw new RefusedException($"{ids.Count} nodes are over the {MaxSetNodes} a set holds");
        var hidden = _hidden;
        return ReadAsync<IReadOnlyDictionary<long, IReadOnlyList<GraphNodeAttrView>>>(async (db, c) =>
        {
            if (ids.Count == 0 || wanted.Count == 0)
                return new Dictionary<long, IReadOnlyList<GraphNodeAttrView>>();
            var rows = Sourced(db.NodeAttrs.AsNoTracking(), hidden).Where(a =>
                ids.Contains(a.NodeId) && wanted.Contains(a.Origin) && visible.Contains(a.OrgId));
            // every row of the slot, removed ones included, each as it was then
            var found = at is { } instant
                ? await AttrsAtAsync(db, rows, instant, c).ConfigureAwait(false)
                : await rows.Where(a => !a.IsRemoved).ToListAsync(c).ConfigureAwait(false);

            return found.GroupBy(a => a.NodeId).ToDictionary(g => g.Key, g => (IReadOnlyList<GraphNodeAttrView>)
            [
                .. g
                    .OrderBy(a => a.Origin, StringComparer.Ordinal).ThenBy(a => a.SourcePath, StringComparer.Ordinal)
                    .Select(a => new GraphNodeAttrView(a.Origin, a.SourcePath, a.Line, a.Json))
            ]);
        }, ct);
    }

    public Task<NodeSources> NodeSourcesAsync(long nodeId, IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds, IReadOnlyCollection<long> orgs,
        CancellationToken ct)
    {
        return NodeSourcesNarrowedAsync(nodeId, origins, nodeKinds, NoNarrowing, orgs, ct);
    }

    public Task<NodeSources> NodeSourcesNarrowedAsync(long nodeId, IReadOnlyCollection<string> origins,
        IReadOnlyCollection<string>? nodeKinds,
        IReadOnlyDictionary<string, IReadOnlyList<string>> originKinds, IReadOnlyCollection<long> orgs,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(origins);
        ArgumentNullException.ThrowIfNull(orgs);
        var (wanted, kinds, visible) = (origins.Distinct(StringComparer.Ordinal).ToList(),
            nodeKinds?.Distinct(StringComparer.Ordinal).ToList(), orgs.ToList());
        var narrow = NarrowArgs(originKinds);
        var hidden = _hidden;
        return ReadAsync(async (db, c) =>
        {
            var attrs = (await Narrowed(db, Sourced(db.NodeAttrs.AsNoTracking(), hidden), narrow).Where(a =>
                        !a.IsRemoved && a.NodeId == nodeId && wanted.Contains(a.Origin) && visible.Contains(a.OrgId))
                    .Select(a => new GraphNodeAttrView(a.Origin, a.SourcePath, a.Line, a.Json)).ToListAsync(c)
                    .ConfigureAwait(false))
                .OrderBy(a => a.Origin, StringComparer.Ordinal).ThenBy(a => a.SourcePath, StringComparer.Ordinal)
                .ToList();
            // the set's edge rule; an implementing file first, then by edge id
            var others = db.Nodes.Where(o =>
                !o.IsRemoved && visible.Contains(o.OrgId) && (kinds == null || kinds.Contains(o.Kind)));
            var rows = await Narrowed(db, Sourced(db.Edges, hidden), narrow).Where(e => !e.IsRemoved &&
                    wanted.Contains(e.Origin) && visible.Contains(e.OrgId) && e.SourcePath != null
                    && ((e.FromId == nodeId && others.Any(o => o.Id == e.ToId)) ||
                        (e.ToId == nodeId && others.Any(o => o.Id == e.FromId))))
                .OrderBy(e => e.Kind == EdgeKinds.Implements ? 0 : 1).ThenBy(e => e.Id).Select(e => e.SourcePath!)
                .ToListAsync(c).ConfigureAwait(false);
            return new NodeSources(attrs, [.. rows.Distinct(StringComparer.Ordinal)]);
        }, ct);
    }

    public Task<IReadOnlyDictionary<string, DateTimeOffset>> SourcesChangedAsync(IReadOnlyCollection<string> paths,
        IReadOnlyCollection<long> orgs, DateTimeOffset after,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(orgs);
        var (keys, visible) = (paths.Distinct(StringComparer.Ordinal).ToList(), orgs.ToList());
        return ReadAsync<IReadOnlyDictionary<string, DateTimeOffset>>(async (db, c) =>
        {
            if (keys.Count == 0)
                return new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
            // the scope's file node only: a work file's change never marks what a personal scope sees
            var rows = await db.Nodes.Where(n =>
                    n.Kind == NodeKinds.File && !n.IsRemoved && visible.Contains(n.OrgId) && keys.Contains(n.Key)
                    && n.FingerprintAt != null && n.FingerprintAt > after)
                .Select(n => new { n.Key, n.FingerprintAt }).ToListAsync(c).ConfigureAwait(false);
            return rows.GroupBy(r => r.Key, StringComparer.Ordinal).ToDictionary(g => g.Key,
                g => g.Max(r => r.FingerprintAt!.Value), StringComparer.Ordinal);
        }, ct);
    }

    public Task<int> SlotSourcesChangedAsync(IReadOnlyCollection<string> origins, IReadOnlyCollection<long> orgs,
        DateTimeOffset after, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(origins);
        ArgumentNullException.ThrowIfNull(orgs);
        var (wanted, visible) = (origins.Distinct(StringComparer.Ordinal).ToList(), orgs.ToList());
        var hidden = _hidden;
        return ReadAsync(async (db, c) =>
        {
            if (wanted.Count == 0)
                return 0;
            var edgeSources = Sourced(db.Edges, hidden)
                .Where(e => !e.IsRemoved && wanted.Contains(e.Origin) && visible.Contains(e.OrgId) &&
                            e.SourcePath != null).Select(e => e.SourcePath!);
            var attrSources = Sourced(db.NodeAttrs, hidden)
                .Where(a => !a.IsRemoved && wanted.Contains(a.Origin) && visible.Contains(a.OrgId))
                .Select(a => a.SourcePath);
            return await db.Nodes.Where(n => n.Kind == NodeKinds.File && !n.IsRemoved && visible.Contains(n.OrgId) &&
                                             n.FingerprintAt != null && n.FingerprintAt > after
                                             && (edgeSources.Contains(n.Key) || attrSources.Contains(n.Key)))
                .CountAsync(c).ConfigureAwait(false);
        }, ct);
    }

    /// <summary>
    /// The live set's membership rule over the state at at, uncut; a change written at the instant is in. Scope is
    /// decided by today's organisation, and rows of hidden sources are no candidates.
    /// </summary>
    private static async Task<StateAt> SelectAtAsync(GraphDbContext db, List<string> origins, List<string>? kinds,
        List<long> visible, DateTimeOffset at, SourceFilter? hidden,
        Dictionary<string, List<string>> narrow, CancellationToken ct)
    {
        if (origins.Count == 0)
            return new StateAt([], [], [], Array.Empty<GraphNodeAttrView>().ToLookup(a => 0L));
        var edgeRows = await Sourced(db.Edges.AsNoTracking(), hidden)
            .Where(e => origins.Contains(e.Origin) && visible.Contains(e.OrgId)).ToListAsync(ct)
            .ConfigureAwait(false);
        var attrRows = await Sourced(db.NodeAttrs.AsNoTracking(), hidden)
            .Where(a => origins.Contains(a.Origin) && visible.Contains(a.OrgId)).ToListAsync(ct)
            .ConfigureAwait(false);
        var edgeStates = await StatesAtAsync(db, EdgeEntity, [.. edgeRows.Select(e => e.Id)], at, ct)
            .ConfigureAwait(false);
        var attrStates = await StatesAtAsync(db, NodeAttrEntity, [.. attrRows.Select(a => a.Id)], at, ct)
            .ConfigureAwait(false);
        var edgesThen = new List<GraphEdge>();
        foreach (var row in edgeRows)
        {
            if (!edgeStates.TryGetValue(row.Id, out var state))
                continue; // created after `at`
            var then = ChangeLogReader.Materialize<GraphEdge>(db.Model, state.After);
            if (then.IsRemoved)
                continue;
            then.OrgId = row.OrgId; // today's organisation: it only gets stricter
            edgesThen.Add(then);
        }

        var attrsThen = AttrsThen(db, attrRows, attrStates);

        var candidates = edgesThen.SelectMany(e => new[] { e.FromId, e.ToId }).Concat(attrsThen.Select(a => a.NodeId))
            .Distinct();
        var nodes = (await NodesAtAsync(db, candidates, visible, at, ct).ConfigureAwait(false))
            .Where(n => kinds == null || kinds.Contains(n.Ref.Kind)).ToDictionary(n => n.Id);
        var edges = edgesThen.Where(e => nodes.TryGetValue(e.FromId, out var from) &&
                                         nodes.TryGetValue(e.ToId, out var to)
                                         && Brings(narrow, e.Origin, from.Ref.Kind) &&
                                         Brings(narrow, e.Origin, to.Ref.Kind)).OrderBy(e => e.Id).ToList();
        var attrs = attrsThen.Where(a => nodes.TryGetValue(a.NodeId, out var n) && Brings(narrow, a.Origin, n.Ref.Kind))
            .ToList();
        var ids = edges.SelectMany(e => new[] { e.FromId, e.ToId }).Concat(attrs.Select(a => a.NodeId)).ToHashSet();
        var rows = nodes.Values.Where(n => ids.Contains(n.Id)).OrderBy(n => n.Id)
            .Select(n => new SetNodeRow(n.Id, n.Ref.Kind, n.Ref.Key, n.OrgId)).ToList();
        return new StateAt(nodes, rows, edges,
            attrs.ToLookup(a => a.NodeId, a => new GraphNodeAttrView(a.Origin, a.SourcePath, a.Line, a.Json)));
    }

    private static async Task<List<GraphNodeAttr>> AttrsAtAsync(GraphDbContext db, IQueryable<GraphNodeAttr> rows,
        DateTimeOffset at, CancellationToken ct)
    {
        var all = await rows.ToListAsync(ct).ConfigureAwait(false);
        var states = await StatesAtAsync(db, NodeAttrEntity, [.. all.Select(a => a.Id)], at, ct).ConfigureAwait(false);
        return AttrsThen(db, all, states);
    }

    private static List<GraphNodeAttr> AttrsThen(GraphDbContext db, List<GraphNodeAttr> rows,
        Dictionary<long, ChangeRow> states)
    {
        var then = new List<GraphNodeAttr>();
        foreach (var row in rows)
        {
            if (!states.TryGetValue(row.Id, out var state))
                continue; // written after the instant
            var was = ChangeLogReader.Materialize<GraphNodeAttr>(db.Model, state.After);
            if (!was.IsRemoved)
                then.Add(was);
        }

        return then;
    }

}
