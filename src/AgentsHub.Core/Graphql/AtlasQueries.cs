using AgentsHub.Atlas;
using AgentsHub.Graph;
using AgentsHub.Memory;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The Atlas's site reads (D111): thin over <see cref="IAtlasService" />. Every read takes its organisations through
///     <see cref="GraphScopes.AtlasScopeAsync" /> only (D178): nothing outside them is returned, counted or searched.
/// </summary>
[ExtendObjectType(OperationTypeNames.Query)]
public sealed class AtlasQueries
{
    public const int MaxNodeEdges = 100,
        MaxGenerations = 50,
        MaxContainers = 200,
        MaxContainerPath = 1024,
        MaxScenarios = AtlasService.MaxScenarios;

    private const string EdgeCursor = "ae", GenerationCursor = "ag";

    /// <summary>The eight cards (D180), the newest generation the scope sees and when they were read.</summary>
    public async Task<SiteAtlasHome> GetAtlasHomeAsync(IResolverContext context, [Service] TimeProvider time,
        CancellationToken ct, GraphScopeInput? scope = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        var atlas = Atlas(context);
        var read = await ScopeAsync(context, scope, ct).ConfigureAwait(false);
        return await HomeOfAsync(atlas, read.Scope, time, ct).ConfigureAwait(false);
    }

    /// <summary>The one home read behind the site's <c>atlasHome</c> and the pipe's <c>AtlasHome</c>.</summary>
    internal static async Task<SiteAtlasHome> HomeOfAsync(IAtlasService atlas, AtlasScope scope, TimeProvider time,
        CancellationToken ct)
    {
        var cards = await atlas.HomeAsync(scope, ct).ConfigureAwait(false);
        var latest = (await atlas.GenerationsAsync(scope.Orgs, null, 1, ct, scope.HiddenSources).ConfigureAwait(false))
            .Items;
        return new SiteAtlasHome(
            [.. cards.Select(c => new SiteAtlasCard(Id(c.View), c.Units, c.Capped, c.GeneratedAt, c.Stale))],
            latest.Count > 0 ? SiteAtlasGeneration.Of(latest[0]) : null, time.GetUtcNow())
        { Scope = scope };
    }

    /// <summary>
    ///     The Dynamic view's scenarios of a scope (<see cref="IAtlasService.ScenariosAsync" />), by key, the first
    ///     <paramref name="first" />
    ///     (clamped to 1..<see cref="MaxScenarios" />).
    /// </summary>
    internal static async Task<IReadOnlyList<SiteAtlasScenario>> ScenariosAsync(IResolverContext context,
        AtlasScope scope, int? first, CancellationToken ct)
    {
        var scenarios = await Atlas(context)
            .ScenariosAsync(scope, TaskCursor.Take(first, MaxScenarios, MaxScenarios), ct).ConfigureAwait(false);
        return [.. scenarios.Select(n => new SiteAtlasScenario(n.Ref.ToString(), n.Ref.Key, n.Label))];
    }

    /// <summary>The one view read behind the site's <c>atlasView</c> and the pipe's <c>AtlasView</c>, with the work marks.</summary>
    internal static async Task<SiteAtlasSet> SetOfAsync(IAtlasService atlas, AtlasViewId view, AtlasScope scope,
        HashSet<long> work, DateTimeOffset? asOf,
        TimeProvider time, CancellationToken ct)
    {
        var set = await atlas.ViewAsync(View(view), scope, asOf, ct).ConfigureAwait(false);
        var orgOf = set.Nodes.ToDictionary(n => n.Node.Ref, n => n.Node.OrgId);
        return new SiteAtlasSet(view, [.. set.Nodes.Select(n => NodeOf(n, work))],
            [.. set.Edges.Select(e => EdgeOf(e, orgOf, work))], set.NodesCapped,
            set.EdgesCapped, set.EdgesTotal, set.AttrsCapped,
            set.Generation is { } g ? SiteAtlasGeneration.Of(g) : null, set.AsOf, time.GetUtcNow());
    }

    /// <summary>A view's raw set (D167), now or as of <paramref name="asOf" /> (D170).</summary>
    public async Task<SiteAtlasSet> GetAtlasViewAsync(AtlasViewId view, IResolverContext context,
        [Service] TimeProvider time, CancellationToken ct,
        GraphScopeInput? scope = null, DateTimeOffset? asOf = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        var atlas = Atlas(context);
        var read = await ScopeAsync(context, scope, ct).ConfigureAwait(false);
        return await SetOfAsync(atlas, view, read.Scope, read.Work, asOf, time, ct).ConfigureAwait(false);
    }

    /// <summary>Per view its first 6 matches and its total (D162); views without a match are left out.</summary>
    public async Task<IReadOnlyList<SiteAtlasHitGroup>> GetAtlasSearchAsync(string text, IResolverContext context,
        CancellationToken ct, GraphScopeInput? scope = null)
    {
        var atlas = Atlas(context);
        var read = await ScopeAsync(context, scope, ct).ConfigureAwait(false);
        var groups = await atlas.SearchAsync(text, read.Scope, ct).ConfigureAwait(false);
        return
        [
            .. groups.Select(g =>
                new SiteAtlasHitGroup(Id(g.View), g.Total, [.. g.Hits.Select(h => HitOf(h, read.Work))]))
        ];
    }

    /// <summary>A node of a view with its edges of the view; null when it is not in the view or not visible to the scope.</summary>
    public async Task<SiteAtlasNodeDetail?> GetAtlasNodeAsync(AtlasViewId view, [GraphQLName("ref")] string node,
        IResolverContext context, CancellationToken ct,
        GraphScopeInput? scope = null, DateTimeOffset? asOf = null)
    {
        var atlas = Atlas(context);
        var input = scope ?? new GraphScopeInput();
        var read = await ScopeAsync(context, input, ct).ConfigureAwait(false);
        var r = GraphQueries.ParseRef(node);
        var detail = await atlas.NodeAsync(View(view), r, read.Scope, asOf, null, MaxNodeEdges, ct)
            .ConfigureAwait(false);
        if (detail is null)
            return null;
        // the far ends at the instant the node was read (an instant inside a run is read at its end, D170)
        var first = await ConnectionAsync(context, input, detail, detail.AsOf, ct).ConfigureAwait(false);
        return new SiteAtlasNodeDetail(NodeOf(detail.Node, read.Work), new AtlasNodeRead(View(view), r, input, asOf),
            first, detail.AsOf);
    }

    /// <summary>
    ///     The generations the scope sees, newest first, keyset by id, at most 50 a page, each with the scope's counts
    ///     (D182).
    /// </summary>
    public async Task<AtlasGenerationConnection> GetAtlasGenerationsAsync(IResolverContext context,
        CancellationToken ct, GraphScopeInput? scope = null, int? first = null,
        string? after = null)
    {
        var atlas = Atlas(context);
        long? beforeId = after is null ? null : TaskCursor.Decode<long>(GenerationCursor, after);
        var read = await ScopeAsync(context, scope, ct).ConfigureAwait(false);
        var (items, hasMore) = await atlas
            .GenerationsAsync(read.Scope.Orgs, beforeId, TaskCursor.Take(first, MaxGenerations, MaxGenerations), ct,
                read.Scope.HiddenSources)
            .ConfigureAwait(false);
        var edges = items.Select(g =>
            new AtlasGenerationEdge(TaskCursor.Encode(GenerationCursor, g.Id), SiteAtlasGeneration.Of(g))).ToList();
        return new AtlasGenerationConnection(edges, PageInfo.Forward(edges, e => e.Cursor, hasMore));
    }

    /// <summary>
    ///     The live Tasks overlay (D171): the project's tasks whose graph node cites, names or links to a file under a
    ///     container's folder, counted per status; at most 200 containers. A project the scope does not see answers no task.
    /// </summary>
    public async Task<AtlasTaskOverlay> GetAtlasTaskOverlayAsync(string project, IReadOnlyList<string> containers,
        IResolverContext context, [Service] TimeProvider time,
        CancellationToken ct, GraphScopeInput? scope = null)
    {
        ArgumentNullException.ThrowIfNull(containers);
        ArgumentNullException.ThrowIfNull(time);
        var graph = GraphRead.EnsureOn(context);
        if (containers.Count > MaxContainers)
            throw new RefusedException($"at most {MaxContainers} containers");
        if (containers.Any(string.IsNullOrWhiteSpace))
            throw new RefusedException("a container needs a folder");
        if (containers.Any(c => c.Length > MaxContainerPath))
            throw new RefusedException($"a container folder holds at most {MaxContainerPath} characters");
        var key = project?.Trim() ?? "";
        var target =
            (await TaskScopes.Of(context).ProjectsAsync(ct).ConfigureAwait(false)).FirstOrDefault(p =>
                string.Equals(p.Key, key, StringComparison.Ordinal))
            ?? throw new NotFoundException($"project {project} does not exist");
        var read = await ScopeAsync(context, scope, ct).ConfigureAwait(false);
        // a project of an organisation the scope does not see: no task of it is read, counted or named
        if (!read.Scope.Orgs.Contains(target.OrgId))
            return new AtlasTaskOverlay([.. containers.Select(c => new AtlasContainerTasks(c, []))], 0,
                time.GetUtcNow());
        // as the views read (architecture 8.1, V6): no edge or file from a card the scope does not see
        var seen = read.Scope.HiddenSources.Count > 0 ? graph.WithoutSources(read.Scope.HiddenSources) : graph;
        var touching = await seen.TasksTouchingAsync(containers, read.Scope.Orgs, ct, read.Scope.Admit)
            .ConfigureAwait(false);
        var ubt = context.Services.GetRequiredService<IUbtService>();
        var tasks = new Dictionary<string, TaskView>(StringComparer.Ordinal);
        foreach (var chunk in touching.SelectMany(k => k).Where(k => k.StartsWith(key + "-", StringComparison.Ordinal))
                     .Distinct(StringComparer.Ordinal).Chunk(200))
            foreach (var t in (await ubt.TasksByDisplayIdAsync(chunk, null, ct).ConfigureAwait(false))
                     .Where(t => string.Equals(t.ProjectKey, key, StringComparison.Ordinal)))
                tasks[t.DisplayId] = t;
        var rows = containers.Select((c, i) => new AtlasContainerTasks(c, [
            .. touching[i].Where(tasks.ContainsKey)
                .GroupBy(k => tasks[k].DisplayStatus, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new AtlasTaskCount(g.Key, g.Count()))
        ])).ToList();
        // a task touching two containers counts in both, and once in the total
        var total = touching.SelectMany(k => k).Where(tasks.ContainsKey).Distinct(StringComparer.Ordinal).Count();
        return new AtlasTaskOverlay(rows, total, time.GetUtcNow());
    }

    /// <summary>
    ///     A page of a node detail's edges: the first page as read with the node, any other read again with the same view,
    ///     node, scope
    ///     and instant.
    /// </summary>
    internal static async Task<GraphNodeEdgeConnection> NodeEdgesAsync(IResolverContext context,
        SiteAtlasNodeDetail detail, int? first, string? after, CancellationToken ct)
    {
        var take = TaskCursor.Take(first, MaxNodeEdges, MaxNodeEdges);
        if (after is null && take == MaxNodeEdges)
            return detail.FirstPage;
        long? afterId = after is null ? null : TaskCursor.Decode<long>(EdgeCursor, after);
        var r = detail.Read;
        var read = await ScopeAsync(context, r.Scope, ct).ConfigureAwait(false);
        var page = await Atlas(context).NodeAsync(r.View, r.Node, read.Scope, r.AsOf, afterId, take, ct)
            .ConfigureAwait(false);
        return page is null
            ? new GraphNodeEdgeConnection(0, [], [],
                PageInfo.Forward(Array.Empty<GraphNodeEdgeEdge>(), e => e.Cursor, false))
            : await ConnectionAsync(context, r.Scope, page, page.AsOf, ct).ConfigureAwait(false);
    }

    /// <summary>
    ///     A node detail's edge page as the graph's connection: the far ends with their states (as of the instant when there is
    ///     one).
    /// </summary>
    private static async Task<GraphNodeEdgeConnection> ConnectionAsync(IResolverContext context, GraphScopeInput input,
        AtlasNodeDetail detail, DateTimeOffset? asOf,
        CancellationToken ct)
    {
        var graphRead = await GraphRead.OpenAsync(context, input, ct).ConfigureAwait(false);
        var page = detail.Edges;
        var others = (await graphRead.NodesAsync([.. page.Edges.Select(e => e.Other).DistinctBy(o => o.Id)], ct, asOf)
                .ConfigureAwait(false))
            .ToDictionary(n => n.View.Id);
        var orgOf = new Dictionary<NodeRef, long> { [detail.Node.Node.Ref] = detail.Node.Node.OrgId };
        foreach (var other in page.Edges.Select(e => e.Other))
            orgOf.TryAdd(other.Ref, other.OrgId);
        var edges = page.Edges.Select(e => new GraphNodeEdgeEdge(TaskCursor.Encode(EdgeCursor, e.Edge.Id),
            new GraphNodeEdge(graphRead.Edge(e.Edge, orgOf), others[e.Other.Id], e.Outgoing))).ToList();
        return new GraphNodeEdgeConnection(page.Total,
            [
                .. page.ByKind.OrderBy(k => k.Key, StringComparer.Ordinal)
                    .Select(k => new GraphKindCount(k.Key, k.Value))
            ],
            edges, PageInfo.Forward(edges, e => e.Cursor, page.HasMore));
    }

    /// <summary>The Atlas, or the refusal of a hub without the graph: every Atlas field answers it before any argument check.</summary>
    private static IAtlasService Atlas(IResolverContext context)
    {
        GraphRead.EnsureOn(context);
        return context.Services.GetService<IAtlasService>() ??
               throw new RefusedException("the Atlas is not enabled on this hub (Graph:Enabled)");
    }

    /// <summary>
    ///     The read's scope with the Graph place's memory rule (<see cref="GraphMemory" />, architecture 8.1, V6) and the work
    ///     organisations.
    /// </summary>
    private static async Task<(AtlasScope Scope, HashSet<long> Work)> ScopeAsync(IResolverContext context,
        GraphScopeInput? input, CancellationToken ct)
    {
        input ??= new GraphScopeInput();
        var graph = GraphRead.EnsureOn(context);
        var scope = await GraphScopes.AtlasScopeAsync(context.Services.GetRequiredService<IUbtService>(),
            context.Services.GetService<IMemoryService>(),
            input.Project, input.Org, ct,
            (resolved, orgs, c) => GraphMemory.Of(context, graph, resolved, orgs).AtlasAsync(c)).ConfigureAwait(false);
        var work = (await TaskScopes.Of(context).OrgsAsync(ct).ConfigureAwait(false))
            .Where(o => o.DataClass == DataClass.Work).Select(o => o.Id).ToHashSet();
        return (scope, work);
    }

    /// <summary>The same scope for a read outside a site request (the pipe).</summary>
    internal static async Task<(AtlasScope Scope, HashSet<long> Work)> ScopeAsync(IServiceProvider services,
        IGraphService graph, string? project, string? org,
        CancellationToken ct)
    {
        var ubt = services.GetRequiredService<IUbtService>();
        var scope = await GraphScopes.AtlasScopeAsync(ubt, services.GetService<IMemoryService>(), project, org, ct,
            (resolved, orgs, c) => GraphMemory.Of(services, graph, resolved, orgs).AtlasAsync(c)).ConfigureAwait(false);
        var work = (await ubt.OrgsAsync(ct).ConfigureAwait(false)).Where(o => o.DataClass == DataClass.Work)
            .Select(o => o.Id).ToHashSet();
        return (scope, work);
    }

    private static AtlasView View(AtlasViewId id)
    {
        return Enum.Parse<AtlasView>(id.ToString());
    }

    internal static AtlasViewId Id(AtlasView view)
    {
        return Enum.Parse<AtlasViewId>(view.ToString());
    }

    private static SiteAtlasNode NodeOf(AtlasNodeView n, HashSet<long> work)
    {
        return new SiteAtlasNode(n.Node.Ref.ToString(), n.Node.Ref.Kind, n.Node.Ref.Key, n.Node.Label,
            work.Contains(n.Node.OrgId),
            n.Node.IsUnresolved,
            [.. n.Attrs.Select(a => new AtlasNodeAttr(a.Origin, a.SourcePath, a.Line, a.Json))], n.SourcePath, n.Line,
            n.SourceChanged, n.OffSwitch, n.ProjectKeys);
    }

    /// <summary>A search hit: the node alone (its attributes, source and keys are read when it is opened).</summary>
    private static SiteAtlasNode HitOf(NodeView n, HashSet<long> work)
    {
        return new SiteAtlasNode(n.Ref.ToString(), n.Ref.Kind, n.Ref.Key, n.Label, work.Contains(n.OrgId),
            n.IsUnresolved, [], null,
            null, null, null, []);
    }

    private static SiteAtlasEdge EdgeOf(AtlasEdgeView e, IReadOnlyDictionary<NodeRef, long> orgOf, HashSet<long> work)
    {
        return new SiteAtlasEdge(SiteAtlasGeneration.TypedId("AtlasEdge", e.Edge.Id), e.Edge.From.ToString(),
            e.Edge.To.ToString(),
            e.Edge.Kind, e.Edge.Origin, e.Edge.SourcePath,
            e.Line, e.Attrs,
            work.Contains(e.Edge.OrgId) || IsWork(e.Edge.From, orgOf, work) || IsWork(e.Edge.To, orgOf, work));
    }

    /// <summary>An end of a work organisation (D153: the edge is work-class when either end is).</summary>
    private static bool IsWork(NodeRef end, IReadOnlyDictionary<NodeRef, long> orgOf, HashSet<long> work)
    {
        return orgOf.TryGetValue(end, out var org) && work.Contains(org);
    }
}
