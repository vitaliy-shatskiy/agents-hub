namespace AgentsHub.Core.Graphql;

/// <summary>One row of <c>factActivity</c> with its cursor.</summary>
public sealed record FactActivityEdge(string Cursor, FactActivityItem Node);
