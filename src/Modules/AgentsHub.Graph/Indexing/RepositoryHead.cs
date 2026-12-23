namespace AgentsHub.Graph.Indexing;

/// <summary>HEAD's commit of one repository, or why not; neither: the repository has no commit yet.</summary>
public sealed record RepositoryHead(string Repository, string? Head, string? Problem)
{
    /// <summary>A fresh git init: no failure.</summary>
    public bool NoCommitYet => Head is null && Problem is null;
}
