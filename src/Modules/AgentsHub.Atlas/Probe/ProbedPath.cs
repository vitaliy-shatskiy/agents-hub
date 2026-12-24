namespace AgentsHub.Atlas.Probe;

/// <summary>
/// A path on the machine, its access entries as who|rights|type. Exists null = could not be read.
/// Unnamed: which entries stayed a SID because this machine cannot name them.
/// </summary>
public sealed record ProbedPath(
    bool? Exists,
    string? Owner = null,
    bool Protected = false,
    IReadOnlyList<string>? Access = null,
    UnnamedEntries Unnamed = UnnamedEntries.None);
