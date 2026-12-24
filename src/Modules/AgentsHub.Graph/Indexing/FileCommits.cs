namespace AgentsHub.Graph.Indexing;

/// <summary>
/// One file's commits in a window; Path is repository-relative with "/". Each day is in its commit's own UTC
/// offset (the date part of git's %cI), never the UTC day.
/// </summary>
public sealed record FileCommits(string Path, DateTimeOffset LastCommitAt, IReadOnlyList<DateOnly> Days);
