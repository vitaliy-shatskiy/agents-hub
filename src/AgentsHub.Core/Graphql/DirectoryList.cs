namespace AgentsHub.Core.Graphql;

/// <param name="InProgress">The directory a switch or switch back runs on now; null when none.</param>
public sealed record DirectoryList(
    IReadOnlyList<MemoryDirectoryNode> Items,
    int Switched,
    int Total,
    MemoryDirectoryNode? InProgress);
