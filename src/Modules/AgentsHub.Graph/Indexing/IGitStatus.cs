namespace AgentsHub.Graph.Indexing;

/// <summary>
///     Whether the hub's own git runs and reads the configured repositories, answered in the service's own process.
/// </summary>
public interface IGitStatus
{
    /// <param name="repositories">The configured repositories, never one taken from a request.</param>
    /// <param name="ct">Cancellation is the only exception thrown.</param>
    Task<GitStatusReport> ReadAsync(IReadOnlyCollection<string> repositories, CancellationToken ct);
}
