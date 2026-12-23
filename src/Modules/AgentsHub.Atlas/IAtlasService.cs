using System.Security.Cryptography;
using System.Text;
using AgentsHub.Graph;

namespace AgentsHub.Atlas;

/// <summary>The questions aghub atlas answers (D86).</summary>
public enum AtlasQuestion
{
    /// <summary>What the subject depends on (outgoing references, runs, names).</summary>
    DependsOn,

    DependedOnBy,

    /// <summary>What a hook or script runs, transitively up to 3 hops.</summary>
    Runs,

    /// <summary>The spec decisions whose number the subject's files cite.</summary>
    Decisions
}

/// <summary>A question about a node given by kind and key, or by a path or name the service resolves.</summary>
public sealed record AtlasQuery(AtlasQuestion Question, string Subject, int Limit = 30, string? Project = null);

/// <summary>The answer as TOON for agents (D17), bounded with the truncation stated (D16).</summary>
public sealed record AtlasAnswer(string Text, int Rows, bool Truncated);

/// <summary>The Atlas (D86): views over the Graph module, owning no second copy of the links.</summary>
public interface IAtlasService
{
    /// <summary>A question's answer. Without scope, the personal organisations and that of AtlasQuery.Project are seen.</summary>
    /// <exception cref="Storage.NotFoundException">The subject resolves to no node.</exception>
    Task<AtlasAnswer> AskAsync(AtlasQuery query, CancellationToken ct, AtlasScope? scope = null);

    /// <summary>
    /// The Atlas's generations (D169), newest first, keyset by id, with the counts of orgs only; slots of the hidden
    /// sources are not counted.
    /// </summary>
    /// <exception cref="Storage.RefusedException">A limit outside 1..50.</exception>
    Task<(IReadOnlyList<AtlasGenerationView> Items, bool HasMore)> GenerationsAsync(IReadOnlyCollection<long> orgs,
        long? beforeId, int limit,
        CancellationToken ct, IReadOnlyCollection<string>? hidden = null);

    /// <summary>
    /// The home cards (D180), cached per scope and latest generation. A card is stale when a source of its view changed
    /// after the generation, else when the Atlas is older than 24 hours (D169).
    /// </summary>
    Task<IReadOnlyList<AtlasCard>> HomeAsync(AtlasScope scope, CancellationToken ct);

    /// <summary>
    /// A view's set (D167): at most 2,000 nodes and 6,000 edges of the scope. With asOf (D170) the set as it was then;
    /// project keys and feature-switch marks are still today's.
    /// </summary>
    Task<AtlasSet> ViewAsync(AtlasView view, AtlasScope scope, DateTimeOffset? asOf, CancellationToken ct);

    /// <summary>Per view the first 6 matches of text and the total count; views without a match are left out.</summary>
    Task<IReadOnlyList<AtlasHitGroup>> SearchAsync(string text, AtlasScope scope, CancellationToken ct);

    /// <summary>
    ///     A node of a view with a keyset page of its edges (limit 1 to 100); null when not in the view or not visible.
    /// </summary>
    Task<AtlasNodeDetail?> NodeAsync(AtlasView view, NodeRef node, AtlasScope scope, DateTimeOffset? asOf,
        long? afterEdgeId, int limit, CancellationToken ct);

    /// <summary>
    /// The scenarios of the scope whose steps name node, at most 200, with the step numbers that name it (D34).
    /// Read from the names edges: the Dynamic view's set holds no edge (D27).
    /// </summary>
    Task<IReadOnlyList<ScenarioNaming>> ScenariosNamingAsync(NodeRef node, AtlasScope scope, CancellationToken ct);

    /// <summary>The scope's scenarios by key, the first limit (1 to 200).</summary>
    /// <exception cref="ArgumentOutOfRangeException">A limit outside 1..200.</exception>
    Task<IReadOnlyList<NodeView>> ScenariosAsync(AtlasScope scope, int limit, CancellationToken ct);
}

/// <summary>
/// A scenario that names a node, and the numbers of its steps that do, ascending (D34). Empty when no step says so.
/// </summary>
public sealed record ScenarioNaming(NodeView Scenario, IReadOnlyList<int> Steps);

/// <summary>
/// Whose Atlas a read sees: organisations (D178), node filter (architecture 8.1) and the toolbar's name. Built by the core only;
/// the Atlas module reads no other scope rule.
/// </summary>
public sealed record AtlasScope(IReadOnlyCollection<long> Orgs, AdmitNodes Admit, string Name)
{
    /// <summary>
    ///     Source paths the scope does not see: nothing parsed from one is in any set, search, detail or count.
    /// </summary>
    public IReadOnlyCollection<string> HiddenSources { get; init; } = [];

    /// <summary>
    ///     One cache key per toolbar scope; a card that appears, moves or changes hands gives another key.
    /// </summary>
    public string Key => Name + "|" + string.Join(",", Orgs.Distinct().Order()) + (HiddenSources.Count == 0
        ? ""
        : "|" + Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(
                string.Join('\n',
                    HiddenSources.Select(s => s.ToUpperInvariant()).Distinct(StringComparer.Ordinal)
                        .Order(StringComparer.Ordinal))))));
}

/// <summary>A source file of a node that changed after the latest generation (D169).</summary>
public sealed record AtlasSourceChange(string Path, DateTimeOffset At);

/// <summary>
/// A node of a view. SourcePath and Line come from its first attribute row, else its first edge source.
/// OffSwitch: the config key of the feature switch that is off for the node's module (D177).
/// </summary>
public sealed record AtlasNodeView(
    NodeView Node,
    IReadOnlyList<GraphNodeAttrView> Attrs,
    string? SourcePath,
    int? Line,
    IReadOnlyList<string> ProjectKeys,
    AtlasSourceChange? SourceChanged = null,
    string? OffSwitch = null);

public sealed record AtlasEdgeView(EdgeView Edge, int? Line, string? Attrs);

public sealed record AtlasSet(
    AtlasView View,
    IReadOnlyList<AtlasNodeView> Nodes,
    IReadOnlyList<AtlasEdgeView> Edges,
    bool NodesCapped,
    bool EdgesCapped,
    int EdgesTotal,
    AtlasGenerationView? Generation,
    DateTimeOffset? AsOf)
{
    /// <summary>The attribute rows went over 8 MiB: the nodes past it carry none here.</summary>
    public bool AttrsCapped { get; init; }
}

/// <summary>
///     A home card: the view's units (D180) over the same cut set the view reads; Stale is a Stale constant or null.
/// </summary>
public sealed record AtlasCard(
    AtlasView View,
    IReadOnlyList<AtlasUnit> Units,
    bool Capped,
    DateTimeOffset? GeneratedAt,
    string? Stale)
{
    public const string StaleSourceChanged = "source-changed";

    /// <summary>The Atlas was last generated or checked more than AtlasService.StaleAfter ago.</summary>
    public const string StaleAge = "age";
}

public sealed record AtlasHitGroup(AtlasView View, IReadOnlyList<NodeView> Hits, int Total);

/// <param name="AsOf">The instant read (D170); null for now.</param>
public sealed record AtlasNodeDetail(
    AtlasNodeView Node,
    NodeEdgePage Edges,
    AtlasSourceChange? SourceChanged,
    DateTimeOffset? AsOf = null);

/// <summary>
/// What a view read needs from the hub beyond the graph: the switched-off features, when the last successful
/// atlas-refresh that read its sources ended, and the clock.
/// </summary>
public sealed record AtlasViewOptions(
    IReadOnlyDictionary<string, string>? OffModules = null,
    Func<IReadOnlyCollection<long>, CancellationToken, Task<DateTimeOffset?>>? LastRefreshRead = null,
    TimeProvider? Time = null);