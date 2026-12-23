namespace AgentsHub.Memory;

public sealed record FactPage(IReadOnlyList<FactView> Facts, int Remaining);
