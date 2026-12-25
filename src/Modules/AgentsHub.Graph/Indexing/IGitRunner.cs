namespace AgentsHub.Graph.Indexing;

/// <summary>What SourceHistory asks of git. GitProcess answers it with the configured git, a test with recorded output.</summary>
/// <remarks>Pattern: Ports and Adapters. The contract of each member is GitProcess's.</remarks>
internal interface IGitRunner
{
    Task<string?> StartAsync(CancellationToken ct);

    string NewScratch();

    Task<GitLines> RunLinesAsync(string repoPath, IReadOnlyList<string> args, int maxLines, int maxLineChars,
        CancellationToken ct);

    Task<GitLines> RunInScratchAsync(string scratch, IReadOnlyList<string> args, int maxLines, int maxLineChars,
        CancellationToken ct, string? about = null);

    Task<(int Code, byte[] Output, bool Over, string Error)> RunBytesAsync(string repoPath, IReadOnlyList<string> args,
        int maxBytes, CancellationToken ct);

    void Log(string where, string detail);
}
