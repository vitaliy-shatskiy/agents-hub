namespace AgentsHub.Memory;

/// <summary>
///     The standing facts a scope sees, by fact id, and how many more there are (
///     <see cref="IMemoryService.StandingFactsAsync" />).
/// </summary>
public sealed record StandingFacts(IReadOnlyList<StandingFact> Facts, int More);
