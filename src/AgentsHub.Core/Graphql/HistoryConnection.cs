namespace AgentsHub.Core.Graphql;

public sealed record HistoryConnection(IReadOnlyList<HistoryEdge> Edges, PageInfo PageInfo, int TotalCount);
