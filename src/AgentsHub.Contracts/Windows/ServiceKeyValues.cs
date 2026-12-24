namespace AgentsHub.Contracts.Windows;

/// <summary>A service's registration as its registry key holds it (<see cref="ServiceKey.Read" />).</summary>
/// <param name="Start">The <c>Start</c> value (2 automatic, 3 demand, 4 disabled); null when missing.</param>
/// <param name="ImagePath">The registered image as stored, quotes included.</param>
/// <param name="Environment">The <c>Environment</c> lines in order; empty when missing.</param>
public sealed record ServiceKeyValues(
    string? DisplayName,
    int? Start,
    bool DelayedAutostart,
    string? ObjectName,
    string? ImagePath,
    IReadOnlyList<string> Environment);
