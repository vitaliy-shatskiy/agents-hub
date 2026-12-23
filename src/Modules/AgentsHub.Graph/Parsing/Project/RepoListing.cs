namespace AgentsHub.Graph.Parsing.Project;

/// <summary>A work tree's files; each problem names a folder walked instead, ignored files included.</summary>
public sealed record RepoListing(IReadOnlyList<string> Files, IReadOnlyList<string> Problems);