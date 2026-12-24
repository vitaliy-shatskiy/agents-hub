namespace AgentsHub.Core.Graphql;

/// <summary>
///     One attribute row of a node as stored (<c>graph_NodeAttr</c>): <c>json</c> is the stored canonical text,
///     numbers as spelled.
/// </summary>
public sealed record AtlasNodeAttr(string Origin, string SourcePath, int? Line, string Json);
