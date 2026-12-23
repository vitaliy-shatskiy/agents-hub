namespace AgentsHub.Graph.Indexing;

/// <summary>
///     Which files a repository's commits touched, by day, read with the checks and bounds of ISourceHistory.
/// </summary>
public interface ICommitHistory
{
    /// <param name="repository">A configured repository, a full path.</param>
    /// <param name="since">The start of the window (committer date).</param>
    /// <param name="repositories">The configured repositories the caller may read, never one taken from a
    ///     request.</param>
    /// <param name="ct">Cancellation is the only exception thrown; a git failure fills Problem.</param>
    Task<RepositoryCommits> CommitDaysAsync(string repository, DateTimeOffset since,
        IReadOnlyCollection<string> repositories, CancellationToken ct);
}
