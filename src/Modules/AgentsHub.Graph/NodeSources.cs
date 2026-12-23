namespace AgentsHub.Graph;

public sealed record NodeSources(IReadOnlyList<GraphNodeAttrView> Attrs, IReadOnlyList<string> EdgeSources);
