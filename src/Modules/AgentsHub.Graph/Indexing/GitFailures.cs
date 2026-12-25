namespace AgentsHub.Graph.Indexing;

/// <summary>How a failed git call is told: what git or the system said goes to the hub's log, the caller gets the hub's sentence.</summary>
internal static class GitFailures
{
    /// <summary>Logs what git said; the exception carries Unreadable only.</summary>
    public static InvalidOperationException Failed(this IGitRunner git, string repoPath, int code, string error)
    {
        git.Log(repoPath, $"exit {code}: {error}");
        return new InvalidOperationException(GitProcess.Unreadable(repoPath));
    }

    /// <summary>Logs a system exception and tells it as Unreadable.</summary>
    public static string Unread(this IGitRunner git, string repoPath, Exception ex)
    {
        git.Log(repoPath, ex.Message);
        return GitProcess.Unreadable(repoPath);
    }
}
