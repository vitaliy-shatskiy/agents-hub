using HotChocolate.Types.Relay;

namespace AgentsHub.Core.Graphql;

/// <summary>A directory's byte-for-byte comparison with the hub's rendering (the directory's round trip).</summary>
public sealed record DirectoryComparison(
    [property: ID("MemoryDirectory")] string Directory,
    bool Identical,
    int Files,
    int Differing,
    int Unreadable,
    IReadOnlyList<string> Lines,
    MemoryCardNode? FirstDifferingCard);
