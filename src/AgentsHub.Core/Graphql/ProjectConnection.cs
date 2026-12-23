namespace AgentsHub.Core.Graphql;

public sealed record ProjectConnection(IReadOnlyList<ProjectEdge> Edges, PageInfo PageInfo);
