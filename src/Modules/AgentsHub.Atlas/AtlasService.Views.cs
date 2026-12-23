using System.Text.Json;
using AgentsHub.Atlas.Overlay;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Storage;
using AgentsHub.Ubt;

namespace AgentsHub.Atlas;

/// <summary>
/// The site's Atlas reads: home cards, a view's set, search, node detail. Every member reads only the organisations
/// of its AtlasScope (D178).
/// </summary>
public sealed partial class AtlasService
{
    /// <summary>The longest search text, in UTF-16 code units.</summary>
    public const int MaxSearchText = 256;

    public const int SearchHits = 6;

    public const int MaxNodeEdges = 100;

    /// <summary>A card is stale when the Atlas is older than this (D169).</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(24);

    // the scope's fact filter decides the visibility of these kinds
    private static readonly string[] Filtered = [NodeKinds.Fact, NodeKinds.Task, NodeKinds.Card];

    // per scope, for the latest generation it sees
    private readonly Dictionary<string, (long Generation,
        IReadOnlyList<(AtlasView View, IReadOnlyList<AtlasUnit> Units, bool Capped)> Cards)> _home =
        new(StringComparer.Ordinal);

    private readonly Lock _homeLock = new();

    private readonly AtlasViewOptions _views = viewOptions ?? new AtlasViewOptions();

    private TimeProvider Clock => _views.Time ?? TimeProvider.System;

    public async Task<IReadOnlyList<AtlasCard>> HomeAsync(AtlasScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var orgs = Orgs(scope);
        var latest = await LatestAsync(orgs, scope.HiddenSources, ct).ConfigureAwait(false);
        var generation = latest?.Id ?? 0;
        IReadOnlyList<(AtlasView View, IReadOnlyList<AtlasUnit> Units, bool Capped)>? cards = null;
        lock (_homeLock)
        {
            if (_home.TryGetValue(scope.Key, out var hit) && hit.Generation == generation)
                cards = hit.Cards;
        }

        if (cards is null)
        {
            var built = new List<(AtlasView, IReadOnlyList<AtlasUnit>, bool)>();
            foreach (var def in AtlasViews.All)
            {
                var counts = await Seen(scope).ParsedSetCountsNarrowedAsync(def.Origins, def.NodeKinds, def.OriginKinds,
                    orgs, AtlasViews.NodeCap, AtlasViews.EdgeCap,
                    AtlasViews.Fields(def.View), ct, scope.Admit).ConfigureAwait(false);
                built.Add((def.View, AtlasViews.Units(def.View, AtlasViews.InputsOf(counts)),
                    counts.NodesCapped || counts.EdgesCapped));
            }

            cards = built;
            // cached only while no view reads a kind the fact filter can refuse: its visibility moves without a
            // generation
            if (AtlasViews.All.All(d => d.NodeKinds is { } kinds && !kinds.Any(Filtered.Contains)))
                lock (_homeLock)
                {
                    _home[scope.Key] = (generation, cards);
                }
        }

        var at = await GeneratedAtAsync(latest, orgs, ct).ConfigureAwait(false);
        var old = at is { } t && Clock.GetUtcNow() - t > StaleAfter;
        var result = new List<AtlasCard>(cards.Count);
        foreach (var (view, units, capped) in cards)
        {
            // never cached: a source changes without a generation
            var changed = latest is not null
                          && await Seen(scope)
                              .SlotSourcesChangedAsync(AtlasViews.Def(view).Origins, orgs, latest.At, ct)
                              .ConfigureAwait(false) > 0;
            var stale = old ? AtlasCard.StaleAge : null;
            result.Add(new AtlasCard(view, units, capped, at, changed ? AtlasCard.StaleSourceChanged : stale));
        }

        return result;
    }

    public async Task<AtlasSet> ViewAsync(AtlasView view, AtlasScope scope, DateTimeOffset? asOf, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var def = AtlasViews.Def(view);
        var orgs = Orgs(scope);
        ParsedSet set;
        AtlasGenerationView? latest;
        DateTimeOffset? read = null;
        if (asOf is { } at)
        {
            // D170: an instant inside a run is read at the run's end
            (read, latest) = await AsOfAsync(orgs, scope.HiddenSources, at, ct).ConfigureAwait(false);
            set = await Seen(scope).ParsedSetAtNarrowedAsync(def.Origins, def.NodeKinds, def.OriginKinds, orgs,
                read.Value, AtlasViews.NodeCap, AtlasViews.EdgeCap, ct, scope.Admit,
                AtlasViews.Fields(view)).ConfigureAwait(false);
        }
        else
        {
            set = await Seen(scope).ParsedSetNarrowedAsync(def.Origins, def.NodeKinds, def.OriginKinds, orgs,
                    AtlasViews.NodeCap, AtlasViews.EdgeCap, ct, scope.Admit, AtlasViews.Fields(view))
                .ConfigureAwait(false);
            latest = await LatestAsync(orgs, scope.HiddenSources, ct).ConfigureAwait(false);
        }

        var byRef = set.Nodes.ToDictionary(n => n.Node.Ref, n => n.Node.Id);
        var edgeSources = EdgeSourcesOf(set, byRef);
        var context = await ContextAsync(orgs, read is null ? latest : null,
            set.Nodes.SelectMany(n => n.Attrs.Select(a => a.SourcePath)).Concat(edgeSources.Values.SelectMany(l => l)),
            ct).ConfigureAwait(false);
        // overlays (D175) are read after the set, under the same scope: they add no node and no edge
        var overlays = def.Overlays.Count == 0 || set.Nodes.Count == 0
            ? null
            : await Seen(scope).NodeAttrsAsync([.. set.Nodes.Select(n => n.Node.Id)], def.Overlays, orgs, read, ct)
                .ConfigureAwait(false);
        if (overlays is not null && def.Overlays.Contains(CommitCounts.Origin, StringComparer.Ordinal))
            overlays = WithComponentCommits(set, byRef, overlays);
        var nodes = set.Nodes
            .Select(n => NodeOf(n.Node, n.Attrs, edgeSources.GetValueOrDefault(n.Node.Id) ?? [], context))
            .Select(n =>
                overlays is not null && overlays.TryGetValue(n.Node.Id, out var rows)
                    ? n with { Attrs = [.. n.Attrs, .. rows] }
                    : n).ToList();
        return new AtlasSet(view, nodes, [.. set.Edges.Select(e => new AtlasEdgeView(e.Edge, e.Line, e.Attrs))],
            set.NodesCapped, set.EdgesCapped, set.EdgesTotal,
            latest, read)
        {
            AttrsCapped = set.AttrsCapped
        };
    }

    // implements edges first (the file that defines a table), then by edge id: a node's source is its first
    private static Dictionary<long, List<string>> EdgeSourcesOf(ParsedSet set, Dictionary<NodeRef, long> byRef)
    {
        var edgeSources = new Dictionary<long, List<string>>();
        foreach (var edge in ImplementsFirst(set.Edges.Select(e => e.Edge).Where(e => e.SourcePath is not null),
                     e => e.Kind))
            foreach (var id in new[] { edge.From, edge.To }.Where(byRef.ContainsKey).Select(end => byRef[end]))
            {
                if (!edgeSources.TryGetValue(id, out var list))
                    edgeSources[id] = list = [];
                list.Add(edge.SourcePath!);
            }

        return edgeSources;
    }

    public async Task<IReadOnlyList<AtlasHitGroup>> SearchAsync(string text, AtlasScope scope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (string.IsNullOrWhiteSpace(text))
            throw new RefusedException("a search needs a text");
        if (text.Length > MaxSearchText)
            throw new RefusedException($"a search text holds at most {MaxSearchText} characters");
        var orgs = Orgs(scope);
        var groups = new List<AtlasHitGroup>();
        foreach (var def in AtlasViews.All.Where(d => d.Origins.Count > 0))
        {
            // origins filter before the cut, so another view's matches never take a hit
            var hits = await Seen(scope).FindNodesNarrowedAsync(text.Trim(), SearchHits, orgs, def.Origins,
                    def.NodeKinds, def.OriginKinds, ct, admit: scope.Admit)
                .ConfigureAwait(false);
            if (hits.Count == 0)
                continue;
            var total = await Seen(scope)
                .CountNodesNarrowedAsync(text.Trim(), def.Origins, def.NodeKinds, def.OriginKinds, orgs, scope.Admit,
                    ct).ConfigureAwait(false);
            groups.Add(new AtlasHitGroup(def.View, [.. hits.Select(h => h.Node)], total));
        }

        return groups;
    }

    public async Task<AtlasNodeDetail?> NodeAsync(AtlasView view, NodeRef node, AtlasScope scope, DateTimeOffset? asOf,
        long? afterEdgeId, int limit,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (limit is < 1 or > MaxNodeEdges)
            throw new RefusedException($"limit {limit} is outside 1..{MaxNodeEdges}");
        var def = AtlasViews.Def(view);
        var orgs = Orgs(scope);
        if (asOf is { } at)
            return await NodeAtAsync(def, node, scope, orgs, at, afterEdgeId, limit, ct).ConfigureAwait(false);
        var found = await _graph.NodeAsync(node, ct).ConfigureAwait(false);
        if (found is null || !orgs.Contains(found.OrgId) ||
            (def.NodeKinds is { } kinds && !kinds.Contains(found.Ref.Kind, StringComparer.Ordinal)))
            return null;
        if (!(await scope.Admit([found], ct).ConfigureAwait(false)).Contains(found.Id))
            return null;
        NodeEdgePage page;
        try
        {
            page = await Seen(scope).NodeEdgesNarrowedAsync(node, orgs, afterEdgeId, limit, def.Origins, def.NodeKinds,
                    def.OriginKinds, ct, scope.Admit)
                .ConfigureAwait(false);
        }
        catch (NotFoundException)
        {
            return null;
        }

        var sources = await Seen(scope)
            .NodeSourcesNarrowedAsync(found.Id, def.Origins, def.NodeKinds, def.OriginKinds, orgs, ct)
            .ConfigureAwait(false);
        if (sources.Attrs.Count == 0 && sources.EdgeSources.Count == 0)
            return null;
        var latest = await LatestAsync(orgs, scope.HiddenSources, ct).ConfigureAwait(false);
        var context =
            await ContextAsync(orgs, latest, sources.Attrs.Select(a => a.SourcePath).Concat(sources.EdgeSources), ct)
                .ConfigureAwait(false);
        var detail = NodeOf(found, sources.Attrs, sources.EdgeSources, context);
        return new AtlasNodeDetail(detail, page, detail.SourceChanged);
    }

    public async Task<IReadOnlyList<ScenarioNaming>> ScenariosNamingAsync(NodeRef node, AtlasScope scope,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var orgs = Orgs(scope);
        var found = await _graph.NodeAsync(node, ct).ConfigureAwait(false);
        if (found is null || !orgs.Contains(found.OrgId) ||
            !(await scope.Admit([found], ct).ConfigureAwait(false)).Contains(found.Id))
            return [];
        // same visibility as every view read (architecture 8.1); the kind is asked of the store so the cap counts scenarios only
        var seen = Seen(scope);
        var scenarios = (await seen.AdjacentOfKindAsync(found.Id, EdgeKinds.Names, false, NodeKinds.Scenario, orgs, 200,
            ct,
            scope.Admit).ConfigureAwait(false)).Nodes;
        var admitted = await scope.Admit(scenarios, ct).ConfigureAwait(false);
        var named = scenarios.Where(n => admitted.Contains(n.Id)).ToList();
        // one read for all of them, through the scope's reader
        var rows = await seen.NodeAttrsAsync([.. named.Select(n => n.Id)], ["parser:scenarios"], orgs, null, ct)
            .ConfigureAwait(false);
        return
        [
            .. named.Select(scenario => new ScenarioNaming(scenario,
                StepsNaming(rows.GetValueOrDefault(scenario.Id) ?? [], scenario.Ref, found.Ref)))
        ];
    }

    /// <summary>
    /// The store dates files and projects only; a component gets one row merged from the files of the set that
    /// implement it, so nothing outside the scope or the instant is read.
    /// </summary>
    private static IReadOnlyDictionary<long, IReadOnlyList<GraphNodeAttrView>> WithComponentCommits(ParsedSet set,
        Dictionary<NodeRef, long> byRef,
        IReadOnlyDictionary<long, IReadOnlyList<GraphNodeAttrView>> overlays)
    {
        var files = new SortedDictionary<long, SortedSet<long>>();
        foreach (var e in set.Edges.Select(e => e.Edge).Where(e => string.Equals(e.Kind, EdgeKinds.Implements, StringComparison.Ordinal) &&
                                                                   string.Equals(e.From.Kind, NodeKinds.File, StringComparison.Ordinal)
                                                                   && string.Equals(e.To.Kind, NodeKinds.Component, StringComparison.Ordinal)))
            if (byRef.TryGetValue(e.From, out var file) && byRef.TryGetValue(e.To, out var component))
            {
                if (!files.TryGetValue(component, out var owned))
                    files[component] = owned = [];
                owned.Add(file);
            }

        if (files.Count == 0)
            return overlays;
        var merged = overlays.ToDictionary(o => o.Key, o => o.Value);
        foreach (var (component, owned) in files)
        {
            var rows = owned.SelectMany(f => overlays.GetValueOrDefault(f) ?? [])
                .Where(r => string.Equals(r.Origin, CommitCounts.Origin, StringComparison.Ordinal)).ToList();
            if (CommitCounts.Merged(rows.Select(r => r.Json)) is not { } json)
                continue;
            var row = new GraphNodeAttrView(CommitCounts.Origin,
                rows.Select(r => r.SourcePath).Order(StringComparer.Ordinal).First(), null, json);
            merged[component] = [.. overlays.GetValueOrDefault(component) ?? [], row];
        }

        return merged;
    }

    /// <summary>NodeAsync as of an instant (D170), with no source-changed mark.</summary>
    private async Task<AtlasNodeDetail?> NodeAtAsync(AtlasViewDef def, NodeRef node, AtlasScope scope,
        IReadOnlyCollection<long> orgs, DateTimeOffset at, long? afterEdgeId,
        int limit, CancellationToken ct)
    {
        var (read, _) = await AsOfAsync(orgs, scope.HiddenSources, at, ct).ConfigureAwait(false);
        var then = await Seen(scope)
            .ParsedNodeAtNarrowedAsync(node, def.Origins, def.NodeKinds, def.OriginKinds, orgs, read, ct, scope.Admit)
            .ConfigureAwait(false);
        if (then is null)
            return null;
        var after = then.Edges.Where(e => afterEdgeId is not { } a || e.Edge.Id > a).ToList();
        var page = new NodeEdgePage([.. after.Take(limit)], then.Edges.Count,
            then.Edges.GroupBy(e => e.Edge.Kind, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal), after.Count > limit);
        var edgeSources = ImplementsFirst(then.Edges, e => e.Edge.Kind).Select(e => e.Edge.SourcePath).OfType<string>()
            .Distinct(StringComparer.Ordinal).ToList();
        var context = await ContextAsync(orgs, null, [], ct).ConfigureAwait(false);
        var detail = NodeOf(then.Node.Node, then.Node.Attrs, edgeSources, context);
        return new AtlasNodeDetail(detail, page, null, read);
    }

    // with no generations kept, the instant as given
    private async Task<(DateTimeOffset Read, AtlasGenerationView? Generation)> AsOfAsync(IReadOnlyCollection<long> orgs,
        IReadOnlyCollection<string> hidden, DateTimeOffset at, CancellationToken ct)
    {
        return generations is null
            ? (at, null)
            : await generations.AsOfAsync(orgs, at, ct, hidden).ConfigureAwait(false);
    }

    private async Task<NodeContext> ContextAsync(IReadOnlyCollection<long> orgs, AtlasGenerationView? latest,
        IEnumerable<string> paths, CancellationToken ct)
    {
        var repos = await _ubt.RepoProjectsAsync(orgs, ct).ConfigureAwait(false);
        var changed = latest is null
            ? new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal)
            : await _graph.SourcesChangedAsync([.. paths.Distinct(StringComparer.Ordinal)], orgs, latest.At, ct)
                .ConfigureAwait(false);
        return new NodeContext(repos, changed);
    }

    /// <summary>A table counts for a step through the step's tables; names are of the scenario's repository.</summary>
    private static List<int> StepsNaming(IReadOnlyList<GraphNodeAttrView> rows, NodeRef scenario, NodeRef node)
    {
        var asked = $"{node.Kind}:{node.Key}";
        var at = scenario.Key.LastIndexOf("@scenario:", StringComparison.Ordinal);
        var table = string.Equals(node.Kind, NodeKinds.Table, StringComparison.Ordinal) && at >= 0 &&
                    node.Key.StartsWith(scenario.Key[..(at + 1)], StringComparison.Ordinal)
            ? node.Key[(at + 1)..]
            : null;
        var steps = new SortedSet<int>();
        foreach (var row in rows)
        {
            using var doc = JsonDocument.Parse(row.Json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("steps", out var list) || list.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var step in list.EnumerateArray())
                if (step.ValueKind == JsonValueKind.Object && step.TryGetProperty("n", out var n) &&
                    n.TryGetInt32(out var number) && StepNames(step, asked, table))
                    steps.Add(number);
        }

        return [.. steps];
    }

    private static bool StepNames(JsonElement step, string asked, string? table)
    {
        if (step.TryGetProperty("node", out var s) && s.ValueKind == JsonValueKind.String &&
            string.Equals(s.GetString(), asked, StringComparison.Ordinal))
            return true;
        return table is not null && step.TryGetProperty("tables", out var tables) &&
               tables.ValueKind == JsonValueKind.Array &&
               tables.EnumerateArray().Any(t =>
                   t.ValueKind == JsonValueKind.String && string.Equals(t.GetString(), table, StringComparison.Ordinal));
    }

    private AtlasNodeView NodeOf(NodeView node, IReadOnlyList<GraphNodeAttrView> attrs,
        IReadOnlyList<string> edgeSources, NodeContext context)
    {
        var first = attrs.Count > 0 ? attrs[0] : null;
        var paths = attrs.Select(a => a.SourcePath).Concat(edgeSources).Distinct(StringComparer.Ordinal).ToList();
        // a planned node's project is the planned file's projectKey (D22), not the repository it lies in
        var planned = PlannedKeys(attrs);
        var keys = planned.Count > 0
            ? planned
            : paths.Select(p => RepoProjects.KeyFor(p, context.Repos)).OfType<string>().Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal).ToList();
        var change = paths.Where(context.Changed.ContainsKey).Select(p => new AtlasSourceChange(p, context.Changed[p]))
            .OrderByDescending(c => c.At).ThenBy(c => c.Path, StringComparer.Ordinal).FirstOrDefault();
        return new AtlasNodeView(node, attrs, first?.SourcePath ?? (edgeSources.Count > 0 ? edgeSources[0] : null),
            first?.Line, keys, change, OffSwitchOf(attrs));
    }

    private static List<string> PlannedKeys(IReadOnlyList<GraphNodeAttrView> attrs)
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var a in attrs.Where(a => string.Equals(a.Origin, "parser:planned", StringComparison.Ordinal)))
        {
            using var doc = JsonDocument.Parse(a.Json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("projectKey", out var k) && k.ValueKind == JsonValueKind.String
                && k.GetString() is { Length: > 0 } key)
                keys.Add(key); // an empty key is none: the node falls back to its paths
        }

        return [.. keys];
    }

    /// <summary>The switch key of the node's off module (D177), matched whole or by its last dotted segment.</summary>
    private string? OffSwitchOf(IReadOnlyList<GraphNodeAttrView> attrs)
    {
        if (_views.OffModules is not { Count: > 0 } off)
            return null;
        foreach (var a in attrs)
        {
            using var doc = JsonDocument.Parse(a.Json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("module", out var m) || m.ValueKind != JsonValueKind.String)
                continue;
            var module = m.GetString()!;
            foreach (var (name, key) in off)
                if (string.Equals(module, name, StringComparison.OrdinalIgnoreCase) ||
                    module.EndsWith("." + name, StringComparison.OrdinalIgnoreCase))
                    return key;
        }

        return null;
    }

    // the later of the newest generation and the last refresh: a quiet run writes no generation and still checked
    private async Task<DateTimeOffset?> GeneratedAtAsync(AtlasGenerationView? latest, IReadOnlyCollection<long> orgs,
        CancellationToken ct)
    {
        var read = _views.LastRefreshRead is { } f ? await f(orgs, ct).ConfigureAwait(false) : null;
        return (latest?.At, read) switch
        {
            (null, var r) => r,
            (var g, null) => g,
            var (g, r) => g > r ? g : r
        };
    }

    private async Task<AtlasGenerationView?> LatestAsync(IReadOnlyCollection<long> orgs,
        IReadOnlyCollection<string> hidden, CancellationToken ct)
    {
        return generations is null ? null : await FirstAsync(generations, orgs, hidden, ct).ConfigureAwait(false);
    }

    private static async Task<AtlasGenerationView?> FirstAsync(AtlasGenerations generations,
        IReadOnlyCollection<long> orgs, IReadOnlyCollection<string> hidden, CancellationToken ct)
    {
        var items = (await generations.PageAsync(orgs, null, 1, ct, hidden).ConfigureAwait(false)).Items;
        return items.Count > 0 ? items[0] : null;
    }

    private static IEnumerable<T> ImplementsFirst<T>(IEnumerable<T> edges, Func<T, string> kind)
    {
        return edges.OrderBy(e => string.Equals(kind(e), EdgeKinds.Implements, StringComparison.Ordinal) ? 0 : 1);
    }

    // hidden sources are removed before any read selects, cuts or counts
    private IGraphService Seen(AtlasScope scope)
    {
        return scope.HiddenSources.Count > 0 ? _graph.WithoutSources(scope.HiddenSources) : _graph;
    }

    private static IReadOnlyCollection<long> Orgs(AtlasScope scope)
    {
        if (scope.Orgs is null)
            throw new ArgumentNullException(nameof(scope), "an Atlas scope names its organisations");
        return [.. scope.Orgs.Distinct()];
    }

    private sealed record NodeContext(
        IReadOnlyList<RepoProjectView> Repos,
        IReadOnlyDictionary<string, DateTimeOffset> Changed);
}