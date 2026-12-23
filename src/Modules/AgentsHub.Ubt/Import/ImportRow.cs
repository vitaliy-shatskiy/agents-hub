using AgentsHub.Ubt.Domain;

namespace AgentsHub.Ubt.Import;

/// <summary>A task to import under its own number; <c>Links</c> point at other rows' numbers and are never readiness types.</summary>
public sealed record ImportRow(
    int Number,
    string ExternalSystem,
    string ExternalId,
    string Type,
    ItemStatus Status,
    string Title,
    string? Description,
    TaskSize? Size,
    DateTimeOffset? ClosedAt,
    string? ClosedReason,
    IReadOnlyList<string> Labels,
    IReadOnlyList<string> Notes,
    IReadOnlyList<(string Type, int ToNumber)> Links);

/// <summary>Any conflict means nothing was written. <c>LastSeq</c> is the log position of this import's last row, 0 when it created nothing.</summary>
public sealed record ImportResult(int Created, int AlreadyPresent, IReadOnlyList<string> Conflicts, long LastSeq = 0);