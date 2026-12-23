namespace AgentsHub.Core.Graphql;

/// <summary>One row of <c>graphActivity</c> with its cursor.</summary>
public sealed record GraphActivityEdge(string Cursor, GraphActivityItem Node);
