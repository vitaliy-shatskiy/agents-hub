namespace AgentsHub.Graph;

public sealed record NodeMatchPage(IReadOnlyList<NodeMatch> Matches, bool HasMore);
