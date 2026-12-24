namespace AgentsHub.Atlas;

/// <summary>
/// A view's definition (D168). NodeKinds null = every kind its origins write; EdgeKinds feeds the client's filters.
/// </summary>
public sealed record AtlasViewDef(
    AtlasView View,
    IReadOnlyList<string> Origins,
    IReadOnlyList<string>? NodeKinds,
    IReadOnlyList<string> EdgeKinds)
{
    /// <summary>
    ///     Origins whose attribute rows decorate the set's nodes (D175); they select no node and no edge.
    /// </summary>
    public IReadOnlyList<string> Overlays { get; init; } = [];

    /// <summary>Origins that bring only some of NodeKinds; an origin not named brings every kind of the view.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> OriginKinds { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
}
