namespace AgentsHub.Graph;

public sealed record SetNode(NodeView Node, IReadOnlyList<GraphNodeAttrView> Attrs);
