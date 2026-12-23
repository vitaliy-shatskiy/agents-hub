namespace AgentsHub.Graph;

public sealed record NodeStep(IReadOnlyList<ReachedNode> Nodes, int Total);
