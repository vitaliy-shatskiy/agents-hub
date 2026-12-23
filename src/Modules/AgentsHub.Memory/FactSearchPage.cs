namespace AgentsHub.Memory;

public sealed record FactSearchPage(IReadOnlyList<FactHit> Hits, int Remaining);
