namespace AgentsHub.Core.Graphql;

/// <summary>One row of <c>atlasSourceVerdicts</c> with its cursor.</summary>
public sealed record AtlasSourceCheckEdge(string Cursor, SiteAtlasSourceCheck Node);
