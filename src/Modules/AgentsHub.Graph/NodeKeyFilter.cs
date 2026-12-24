namespace AgentsHub.Graph;

/// <summary>
///     Card and file nodes a search drops before its limit. An optimisation: the caller's filter still checks every
///     row.
/// </summary>
public sealed record NodeKeyFilter(IReadOnlyCollection<string> Cards, IReadOnlyCollection<string> Hidden);
