using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Memory;
using HotChocolate.Resolvers;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     architecture 8.1, V6, what a graph read of the site shows of memory (<see cref="SiteScopes" />): facts as
///     <see cref="GraphScopes.Admit" />; card nodes and files at card paths only for cards the scope sees; an unresolved
///     card link only when something the scope sees names it. A refused node "does not exist": no slot, no count, never
///     walked through. The Atlas uses the same rule (<see cref="AtlasAsync" />); the pipe's <c>graph show</c> does not.
/// </summary>
internal sealed class GraphMemory
{
    /// <summary>The edge kinds that name an unresolved card link: a card's own link, a fact's or a file's citation.</summary>
    private static readonly string[] Naming = [EdgeKinds.LinksTo, EdgeKinds.Cites];

    private readonly AdmitNodes _facts;

    private readonly IGraphService _graph;
    private readonly IReadOnlyCollection<long> _orgs;
    private readonly Func<CancellationToken, Task<SiteScopes>>? _site;

    private GraphMemory(IGraphService graph, IReadOnlyCollection<long> orgs, AdmitNodes facts,
        Func<CancellationToken, Task<SiteScopes>>? site)
    {
        (_graph, _orgs, _facts, _site) = (graph, orgs, facts, site);
    }

    /// <summary>The node kinds memory can hide: what a node's edges ask about their far ends.</summary>
    public static IReadOnlyCollection<string> Kinds { get; } =
        [NodeKinds.Fact, NodeKinds.Card, NodeKinds.CardRef, NodeKinds.File];

    /// <summary>The filter every graph read of the site passes to the module.</summary>
    public AdmitNodes Admit => (nodes, ct) => AdmitAsync(nodes, null, ct);

    /// <param name="scope">The read's scope, resolved by the read.</param>
    /// <param name="orgs">The organisations it walks.</param>
    public static GraphMemory Of(IResolverContext context, IGraphService graph, OrgScope scope,
        IReadOnlyCollection<long> orgs)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(scope);
        var memory = context.Services.GetService<IMemoryService>();
        var site = FactScope.Of(scope);
        // the memory pages' view exists with the memory on; only a hub whose switches say it is off keeps the organisations alone
        var on = SiteScopes.Applies(memory, context.Services.GetService<HubFeatures>());
        return new GraphMemory(graph, orgs, GraphScopes.Admit(memory, scope),
            on ? ct => SiteScopes.OfAsync(site, context, ct) : null);
    }

    /// <summary>The same rule outside a site request (the pipe's Atlas questions).</summary>
    public static GraphMemory Of(IServiceProvider services, IGraphService graph, OrgScope scope,
        IReadOnlyCollection<long> orgs)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(scope);
        var memory = services.GetService<IMemoryService>();
        var site = FactScope.Of(scope);
        if (!SiteScopes.Applies(memory, services.GetService<HubFeatures>()))
            return new GraphMemory(graph, orgs, GraphScopes.Admit(memory, scope), null);
        var load = new Lazy<Task<SiteScopes>>(() => SiteScopes.LoadAsync(site, services, null, CancellationToken.None));
        return new GraphMemory(graph, orgs, GraphScopes.Admit(memory, scope), _ => load.Value);
    }

    /// <summary>
    ///     What <see cref="GraphScopes.AtlasScopeAsync" /> takes of the rule, for the site's Atlas reads and the pipe's Atlas
    ///     questions alike: the node filter and the sources of the cards the scope does not see.
    /// </summary>
    public async Task<(AdmitNodes Admit, IReadOnlyCollection<string> HiddenSources)> AtlasAsync(CancellationToken ct)
    {
        return (Admit, (await SiteAsync(ct).ConfigureAwait(false))?.HiddenSources ?? []);
    }

    /// <summary>The graph without edges parsed from cards the scope does not see (V2, V5).</summary>
    public async Task<IGraphService> EdgesAsync(CancellationToken ct)
    {
        return await SiteAsync(ct).ConfigureAwait(false) is { HiddenSources.Count: > 0 } site
            ? _graph.WithoutSources(site.HiddenSources)
            : _graph;
    }

    /// <summary>
    ///     What a search leaves out inside its query, before limit and paging, so a refused row takes no page (V2, V5); null
    ///     with memory off.
    /// </summary>
    public async Task<NodeKeyFilter?> SearchKeysAsync(CancellationToken ct)
    {
        return await SiteAsync(ct).ConfigureAwait(false) is { } site
            ? new NodeKeyFilter(site.SeenCards, site.HiddenSources)
            : null;
    }

    /// <summary>
    ///     <see cref="Admit" /> for a picture as of <paramref name="at" /> (D154): visibility is today's, but an unresolved
    ///     link is judged by who named it at that instant.
    /// </summary>
    public AdmitNodes AdmitAsOf(DateTimeOffset at)
    {
        return (nodes, ct) => AdmitAsync(nodes, at, ct);
    }

    /// <summary>The scope's view of memory; null with the memory off.</summary>
    public async Task<SiteScopes?> SiteAsync(CancellationToken ct)
    {
        return _site is null ? null : await _site(ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlySet<long>> AdmitAsync(IReadOnlyList<NodeView> nodes, DateTimeOffset? at,
        CancellationToken ct)
    {
        var admitted = await CardsAndFactsAsync(nodes, ct).ConfigureAwait(false);
        var links = nodes.Where(n => n.Ref.Kind == NodeKinds.CardRef && admitted.Contains(n.Id)).ToList();
        if (_site is null || links.Count == 0)
            return admitted;
        // an unresolved link is a name something wrote: the scope sees it only with one of its writers (two reads for the whole chunk)
        var sources = new Dictionary<long, NodeView>();
        var names = new List<(long Link, long Source)>();
        var site = await _site(ct).ConfigureAwait(false);
        foreach (var kind in Naming)
            foreach (var edge in at is { } then
                         ? await _graph.EdgesToAsOfAsync([.. links.Select(n => n.Ref)], kind, then, ct)
                             .ConfigureAwait(false)
                         : await _graph.EdgesToAsync([.. links.Select(n => n.Ref)], kind, ct).ConfigureAwait(false))
            {
                // an edge parsed from a card the scope does not see names nothing for it
                if (!_orgs.Contains(edge.From.OrgId) || (edge.SourcePath is { } source && site.SeesCardAt(source) is false))
                    continue;
                sources.TryAdd(edge.From.Id, edge.From);
                names.Add((edge.To.Id, edge.From.Id));
            }

        var seen = await CardsAndFactsAsync([.. sources.Values], ct).ConfigureAwait(false);
        var named = names.Where(n => seen.Contains(n.Source)).Select(n => n.Link).ToHashSet();
        admitted.ExceptWith(links.Where(n => !named.Contains(n.Id)).Select(n => n.Id));
        return admitted;
    }

    /// <summary>
    ///     The nodes among <paramref name="nodes" /> that pass V1 (facts) and V2 (cards, files at a card's path); every other
    ///     node
    ///     passes, an unresolved link too (asked in <see cref="AdmitAsync" />).
    /// </summary>
    private async Task<HashSet<long>> CardsAndFactsAsync(IReadOnlyList<NodeView> nodes, CancellationToken ct)
    {
        HashSet<long> admitted = [.. await _facts(nodes, ct).ConfigureAwait(false)];
        var keyed = nodes.Where(n => n.Ref.Kind is NodeKinds.Card or NodeKinds.File).ToList();
        if (_site is null || keyed.Count == 0)
            return admitted;
        var site = await _site(ct).ConfigureAwait(false);
        // a card node no card answers is refused (fail closed); a file that is no card is the organisation's
        admitted.ExceptWith(keyed.Where(n => !(site.SeesCardAt(n.Ref.Key) ?? n.Ref.Kind != NodeKinds.Card))
            .Select(n => n.Id));
        return admitted;
    }
}