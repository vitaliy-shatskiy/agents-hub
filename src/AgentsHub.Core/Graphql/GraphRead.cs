using System.Globalization;
using System.Text;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Memory;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using HotChocolate.Resolvers;

namespace AgentsHub.Core.Graphql;

/// <summary>One graph read's services and resolved scope, and the node states it adds to the nodes it returns.</summary>
internal sealed class GraphRead
{
    /// <summary>Facts per <see cref="IMemoryService.FactsInScopeAsync" /> call (it refuses more).</summary>
    private const int FactStateChunk = 50;

    private readonly GraphMemory _seen;

    private GraphRead(IGraphService graph, IUbtService ubt, IMemoryService? memory, GraphScopeInput input,
        OrgScope scope, IReadOnlyCollection<long> orgs,
        HashSet<long> work, GraphMemory seen, SiteScopes? site)
    {
        _seen = seen;
        Graph = graph;
        Ubt = ubt;
        Memory = memory;
        Input = input;
        Scope = scope;
        Orgs = orgs;
        Work = work;
        Admit = seen.Admit;
        Site = site;
    }

    public IGraphService Graph { get; }
    public IUbtService Ubt { get; }
    public IMemoryService? Memory { get; }
    public GraphScopeInput Input { get; }
    public OrgScope Scope { get; }
    public IReadOnlyCollection<long> Orgs { get; }
    public HashSet<long> Work { get; }

    /// <summary>What the scope sees of memory (architecture 8.1, V6, <see cref="GraphMemory" />): facts, cards and unresolved card links.</summary>
    public AdmitNodes Admit { get; }

    /// <summary>
    ///     The scope's view of memory in a read that returns edges (their source paths, V3); null in any other read - it asks
    ///     memory only when it judges a card or a reason - and with the memory off.
    /// </summary>
    public SiteScopes? Site { get; }

    /// <summary>The rows a search leaves out in its query (<see cref="GraphMemory.SearchKeysAsync" />).</summary>
    public Task<NodeKeyFilter?> SearchKeysAsync(CancellationToken ct)
    {
        return _seen.SearchKeysAsync(ct);
    }

    /// <summary><see cref="Admit" /> for a picture as of <paramref name="at" /> (<see cref="GraphMemory.AdmitAsOf" />).</summary>
    public AdmitNodes AdmitAsOf(DateTimeOffset at)
    {
        return _seen.AdmitAsOf(at);
    }

    /// <summary>The graph service, or the graph-off refusal: every graph field answers it before any argument check.</summary>
    public static IGraphService EnsureOn(IResolverContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Services.GetService<IGraphService>() ??
               throw new RefusedException("the graph is not enabled on this hub (Graph:Enabled)");
    }

    /// <exception cref="RefusedException">
    ///     The graph is off on this hub, or the scope is refused (
    ///     <see cref="GraphScopes.ScopeOfAsync" />).
    /// </exception>
    /// <param name="edges">
    ///     The read returns edges: <see cref="Graph" /> leaves out those parsed from a card the scope does not see
    ///     (<see cref="GraphMemory.EdgesAsync" />), before it walks, counts or pages.
    /// </param>
    public static async Task<GraphRead> OpenAsync(IResolverContext context, GraphScopeInput? input,
        CancellationToken ct, bool edges = false)
    {
        var graph = EnsureOn(context);
        var ubt = context.Services.GetRequiredService<IUbtService>();
        input ??= new GraphScopeInput();
        var known = TaskScopes.Of(context);
        var scope = await GraphScopes.RequestScopeOfAsync(known, input.Project, input.Org, ct).ConfigureAwait(false);
        var orgs = await GraphScopes.RequestVisibleOrgsAsync(known, scope, ct).ConfigureAwait(false);
        var work = (await known.OrgsAsync(ct).ConfigureAwait(false)).Where(o => o.DataClass == DataClass.Work)
            .Select(o => o.Id).ToHashSet();
        var memory = context.Services.GetService<IMemoryService>();
        var seen = GraphMemory.Of(context, graph, scope, orgs);
        if (!edges)
            return new GraphRead(graph, ubt, memory, input, scope, orgs, work, seen, null);
        return new GraphRead(await seen.EdgesAsync(ct).ConfigureAwait(false), ubt, memory, input, scope, orgs, work,
            seen,
            await seen.SiteAsync(ct).ConfigureAwait(false));
    }

    /// <summary>Opaque and typed, so Relay's store never merges it with another type's record of the same number.</summary>
    public static string EdgeId(long id)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"GraphEdge:{id}")));
    }

    /// <remarks>
    ///     The source path of an edge parsed from a card the scope does not see is not sent (V3): a fact two cards hold cites
    ///     once
    ///     per card.
    /// </remarks>
    public SiteGraphEdge Edge(EdgeView e, IReadOnlyDictionary<NodeRef, long> orgOf)
    {
        return new SiteGraphEdge(EdgeId(e.Id), e.From.ToString(), e.To.ToString(), e.Kind, e.Origin,
            Site is null ? e.SourcePath : Site.SourceOf(e.SourcePath), e.Confidence,
            Work.Contains(e.OrgId) || IsWork(e.From, orgOf) || IsWork(e.To, orgOf));
    }

    private bool IsWork(NodeRef end, IReadOnlyDictionary<NodeRef, long> orgOf)
    {
        return orgOf.TryGetValue(end, out var org) && Work.Contains(org);
    }

    /// <summary>
    ///     The nodes with their states, in input order: <c>work</c>, <c>fact</c> on fact nodes, <c>task</c> only for a task of
    ///     an organisation in <see cref="Orgs" /> (as of <paramref name="at" /> when given). The caller passes only nodes that
    ///     passed its checks.
    /// </summary>
    public async Task<List<SiteGraphNode>> NodesAsync(IReadOnlyList<NodeView> views, CancellationToken ct,
        DateTimeOffset? at = null)
    {
        var facts = await FactStatesAsync(views, ct).ConfigureAwait(false);
        var tasks = await TaskStatesAsync(views, at, ct).ConfigureAwait(false);
        return
        [
            .. views.Select(v => new SiteGraphNode(Input, v, Work.Contains(v.OrgId), facts.GetValueOrDefault(v.Id),
                tasks.GetValueOrDefault(v.Id)))
        ];
    }

    /// <summary>The nodes without the task nodes that no task of <see cref="Orgs" /> answers, in input order.</summary>
    public async Task<IReadOnlyList<NodeView>> WithoutMissingTasksAsync(IReadOnlyList<NodeView> views,
        CancellationToken ct)
    {
        var tasks = await TaskStatesAsync(views, null, ct).ConfigureAwait(false);
        return
        [
            .. views.Where(v => !string.Equals(v.Ref.Kind, NodeKinds.Task, StringComparison.Ordinal) ||
                                tasks.ContainsKey(v.Id))
        ];
    }

    private async Task<Dictionary<long, GraphFactState>> FactStatesAsync(IReadOnlyList<NodeView> views,
        CancellationToken ct)
    {
        var states = new Dictionary<long, GraphFactState>();
        if (Memory is null)
            return states;
        var byFact = views.Select(v => (Node: v.Id, Fact: GraphScopes.FactOf(v.Ref))).Where(x => x.Fact is not null)
            .GroupBy(x => x.Fact!.Value).ToDictionary(g => g.Key, g => g.Select(x => x.Node).ToList());
        var live = new Dictionary<long, FactHit>();
        foreach (var chunk in byFact.Keys.Order().Chunk(FactStateChunk))
            foreach (var hit in await Memory.FactsInScopeAsync(chunk, Scope, ct).ConfigureAwait(false))
                live[hit.Id] = hit;
        var stale = live.Values.Where(h => h.IsStale).Select(h => h.Id).ToList();
        var reasons = stale.Count == 0
            ? new Dictionary<long, string?>()
            : await Memory.StaleReasonsAsync(stale, ct).ConfigureAwait(false);
        // a reason names its source: unseen cards and files are redacted (V3)
        var site = stale.Count == 0 ? null : Site ?? await _seen.SiteAsync(ct).ConfigureAwait(false);
        foreach (var (fact, nodes) in byFact)
        {
            GraphFactState state;
            if (!live.TryGetValue(fact, out var hit))
                state = new GraphFactState(false, true, null);
            else if (!hit.IsStale)
                state = new GraphFactState(false, false, null);
            else
            {
                var reason = reasons.GetValueOrDefault(fact);
                state = new GraphFactState(true, false, site is null ? reason : site.ReasonText(reason));
            }

            foreach (var n in nodes)
                states[n] = state;
        }

        return states;
    }

    private async Task<Dictionary<long, GraphTaskState>> TaskStatesAsync(IReadOnlyList<NodeView> views,
        DateTimeOffset? at, CancellationToken ct)
    {
        var states = new Dictionary<long, GraphTaskState>();
        var tasks = views.Where(v => string.Equals(v.Ref.Kind, NodeKinds.Task, StringComparison.Ordinal)).ToList();
        if (tasks.Count == 0)
            return states;
        var projects =
            (await Ubt.ProjectsAsync(ct).ConfigureAwait(false)).ToDictionary(p => p.Key, StringComparer.Ordinal);
        // a task of an organisation the scope does not see keeps its key as the label and no state
        var seen = tasks.Where(v => v.Ref.Key.LastIndexOf('-', StringComparison.Ordinal) is > 0 and var dash &&
                                    projects.TryGetValue(v.Ref.Key[..dash], out var project)
                                    && Orgs.Contains(project.OrgId)).ToList();
        if (seen.Count == 0)
            return states;
        var read = (await Ubt
                .TasksByDisplayIdAsync([.. seen.Select(v => v.Ref.Key).Distinct(StringComparer.Ordinal)], at, ct)
                .ConfigureAwait(false))
            .ToDictionary(t => t.DisplayId, StringComparer.Ordinal);
        foreach (var v in seen)
            if (read.TryGetValue(v.Ref.Key,
                    out var task)) // a cited id no task answers (or none yet at `at`) has no state
                states[v.Id] = new GraphTaskState(task.DisplayId, task.Title, task.DisplayStatus, task.ProjectKey,
                    projects[task.ProjectKey].ColourSlot);
        return states;
    }
}
