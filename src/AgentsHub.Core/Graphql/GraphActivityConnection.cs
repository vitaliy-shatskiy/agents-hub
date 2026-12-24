namespace AgentsHub.Core.Graphql;

/// <summary>A page of <c>graphActivity</c>.</summary>
public sealed record GraphActivityConnection(IReadOnlyList<GraphActivityEdge> Edges, PageInfo PageInfo);
