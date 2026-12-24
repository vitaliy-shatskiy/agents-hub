namespace AgentsHub.Core.Graphql;

/// <summary>A page of <c>factActivity</c>.</summary>
public sealed record FactActivityConnection(IReadOnlyList<FactActivityEdge> Edges, PageInfo PageInfo);
