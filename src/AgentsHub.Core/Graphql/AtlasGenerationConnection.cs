namespace AgentsHub.Core.Graphql;

public sealed record AtlasGenerationConnection(IReadOnlyList<AtlasGenerationEdge> Edges, PageInfo PageInfo);
