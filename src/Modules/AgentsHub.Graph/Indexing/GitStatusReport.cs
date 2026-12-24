namespace AgentsHub.Graph.Indexing;

/// <summary>Why no git is started (null: usable) and, when usable, each configured repository's head.</summary>
public sealed record GitStatusReport(string? Problem, IReadOnlyList<RepositoryHead> Repositories);
