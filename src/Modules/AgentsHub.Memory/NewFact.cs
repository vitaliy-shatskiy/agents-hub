using AgentsHub.Memory.Domain;

namespace AgentsHub.Memory;

/// <summary>A new fact (D81).</summary>
/// <param name="Card">A card slug or real path the fact joins as its last; null = a fact of no card.</param>
public sealed record NewFact(
    long OrgId,
    long? ProjectId,
    FactType Type,
    string Text,
    string? Why = null,
    string? HowToApply = null,
    string? Kind = null,
    string? Card = null,
    string? CheckId = null,
    string? CheckArgs = null,
    DateTimeOffset? ExpiresAt = null)
{
    /// <summary>Both or neither; empty = none.</summary>
    public string? TriggerTool { get; init; }

    public string? TriggerMatch { get; init; }

    public bool TriggerSubagents { get; init; }
}
