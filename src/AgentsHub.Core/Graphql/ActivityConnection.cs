namespace AgentsHub.Core.Graphql;

public sealed record ActivityConnection(IReadOnlyList<ActivityEdge> Edges, PageInfo PageInfo);
