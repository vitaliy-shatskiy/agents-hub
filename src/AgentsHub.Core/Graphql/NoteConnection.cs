namespace AgentsHub.Core.Graphql;

public sealed record NoteConnection(IReadOnlyList<NoteEdge> Edges, PageInfo PageInfo, int TotalCount);
