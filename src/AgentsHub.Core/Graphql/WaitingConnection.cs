namespace AgentsHub.Core.Graphql;

public sealed record WaitingConnection(IReadOnlyList<WaitingEdge> Edges, PageInfo PageInfo, int TotalCount);
