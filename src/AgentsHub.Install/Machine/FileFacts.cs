namespace AgentsHub.Install.Machine;

/// <summary>Read without following a link.</summary>
public sealed record FileFacts(
    string Path,
    bool IsDirectory,
    bool IsReparsePoint,
    long Length,
    DateTimeOffset CreatedUtc,
    DateTimeOffset LastWriteUtc);
