namespace AgentsHub.Core.Graphql;

/// <summary>A page of <c>atlasSourceVerdicts</c>.</summary>
public sealed record AtlasSourceCheckConnection(IReadOnlyList<AtlasSourceCheckEdge> Edges, PageInfo PageInfo);
