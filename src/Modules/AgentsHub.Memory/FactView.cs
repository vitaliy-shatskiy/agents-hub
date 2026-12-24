using AgentsHub.Memory.Domain;

namespace AgentsHub.Memory;

/// <summary>A fact as callers see it. <see cref="Cards" /> are the real paths of the cards that show it.</summary>
public sealed record FactView(
    long Id,
    string DisplayId,
    long OrgId,
    long? ProjectId,
    FactType Type,
    string? Kind,
    string Text,
    string? Why,
    string? HowToApply,
    DateTimeOffset ValidFrom,
    DateTimeOffset? ValidTo,
    string SourceKind,
    string? SourceRef,
    long? SupersedesId,
    DateTimeOffset? VerifiedAt,
    string? CheckId,
    bool IsStale,
    string? StaleReason,
    IReadOnlyList<string> Cards,
    long Revision,
    string? RetireReason = null,
    long? MergedIntoId = null,
    string? CheckArgs = null,
    DateTimeOffset? ExpiresAt = null)
{
    /// <summary>When the fact began to show <c>check:</c>; null when it does not, or the reader did not ask.</summary>
    public DateTimeOffset? AgedSince { get; init; }

    public string? TriggerTool { get; init; }

    public string? TriggerMatch { get; init; }

    public bool TriggerSubagents { get; init; }

    /// <summary>Named facts that changed since, one line each; null = none.</summary>
    public string? SourceChanged { get; init; }
}
