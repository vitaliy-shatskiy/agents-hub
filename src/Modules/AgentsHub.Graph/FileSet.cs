namespace AgentsHub.Graph;

/// <summary>
///     File nodes named without loading them: one file, everything under a directory, or a node's implementers.
/// </summary>
public sealed record FileSet
{
    private FileSet()
    {
    }

    public long? NodeId { get; private init; }

    public string? Directory { get; private init; }

    public long? ImplementingId { get; private init; }

    public static FileSet Of(long fileNodeId)
    {
        return new FileSet { NodeId = fileNodeId };
    }

    public static FileSet Under(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        return new FileSet { Directory = directory };
    }

    public static FileSet Implementing(long nodeId)
    {
        return new FileSet { ImplementingId = nodeId };
    }
}
