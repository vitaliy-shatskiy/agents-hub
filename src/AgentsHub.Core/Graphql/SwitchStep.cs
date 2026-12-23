using HotChocolate.Types.Relay;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     A step of a switch (D146): 1 compare byte for byte, 2 keep the originals in the hub, 3 mark the directory
///     hub-owned, 4 write
///     the generated files; then one with <see cref="Done" /> (or <see cref="Error" />).
/// </summary>
public sealed record SwitchStep(
    [property: ID("MemoryDirectory")] string Directory,
    int Step,
    int Of,
    string Name,
    bool Done,
    string? Error);
