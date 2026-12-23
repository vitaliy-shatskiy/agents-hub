namespace AgentsHub.Graph;

public sealed record NodePage(IReadOnlyList<NodeView> Nodes, int Total);
