namespace AgentsHub.Atlas.Probe;

/// <summary>A service as the machine registered it; StartMode is auto, demand or disabled.</summary>
public sealed record ProbedService(
    string? DisplayName,
    string? StartMode,
    bool Delayed,
    string? StartName,
    string? PathName,
    string? State,
    IReadOnlyList<string> Environment);
