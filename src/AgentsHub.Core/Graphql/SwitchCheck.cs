using HotChocolate.Types.Relay;

namespace AgentsHub.Core.Graphql;

/// <summary>Whether a switch (or switch back) would run now and why not, asked when the dialog opens, before any passkey.</summary>
/// <param name="WorkBeforePersonal">A work organisation's directory while a personal one is still in the shadow phase.</param>
public sealed record SwitchCheck(
    [property: ID("MemoryDirectory")] string Directory,
    bool Ready,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<string> CardFiles,
    int CardFileCount,
    bool WorkBeforePersonal);
