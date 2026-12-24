namespace AgentsHub.Graph.Indexing;

/// <summary>
/// A repository's commits since Since, per file. Cut: older commits are missing. Unreadable: paths git quoted, not
/// taken. Problem: why nothing was read. TreeCut: files were not filtered by HEAD's tree, so deleted ones may show.
/// </summary>
public sealed record RepositoryCommits(
    string Repository,
    DateTimeOffset Since,
    IReadOnlyList<FileCommits> Files,
    bool Cut,
    int Unreadable,
    string? Problem,
    bool TreeCut = false);
