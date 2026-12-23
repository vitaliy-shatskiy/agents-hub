namespace AgentsHub.Graph;

/// <summary>A set node at an instant, with every edge of the set touching it then, uncut.</summary>
public sealed record ParsedNodeAt(SetNode Node, IReadOnlyList<NodeEdge> Edges);
