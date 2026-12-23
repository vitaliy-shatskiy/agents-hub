namespace AgentsHub.Core.Graphql;

public sealed record ImportResult(
    MemoryDirectoryNode Directory,
    int Cards,
    int Facts,
    int SourceLines,
    int LinesLanded,
    IReadOnlyList<string> Unreadable);
