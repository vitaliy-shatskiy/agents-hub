using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.Ubt;

public sealed record OrgView(long Id, string Name, DataClass DataClass);

/// <summary><c>ColourSlot</c> is the badge colour, 1 to 8; null for an unconfirmed project.</summary>
public sealed record ProjectView(long Id, long OrgId, string Key, string Name, bool Confirmed, int? ColourSlot = null);

public sealed record TaskView(
    long Id,
    string DisplayId,
    string ProjectKey,
    string Type,
    string Title,
    ItemStatus Status,
    string DisplayStatus,
    bool IsBlocked,
    Priority Priority,
    TaskSize? Size,
    decimal? Hours,
    string? Description,
    string? Design,
    string? Acceptance,
    DateTimeOffset? DeferUntil,
    DateTimeOffset? DueAt,
    string? ExternalSystem,
    string? ExternalId,
    string? ClaimedBy,
    DateTimeOffset? ClosedAt,
    string? ClosedReason,
    IReadOnlyList<string> Labels,
    long Revision,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

/// <summary>A live link <c>From &lt;Type&gt; To</c> between two display ids.</summary>
public sealed record LinkView(long Id, string From, string To, string Type);

/// <summary><c>Rank</c> is FTS5's bm25 rank, lower is better; <c>Snippet</c> marks matched terms with <c>[</c> <c>]</c>.</summary>
public sealed record FindHit(
    string DisplayId,
    string Title,
    ItemStatus Status,
    string Snippet,
    double Rank,
    DateTimeOffset UpdatedAt);

public sealed record FindPage(IReadOnlyList<FindHit> Hits, int Remaining);

/// <summary>
///     A page of a project's change log in commit order; the next page starts after <see cref="LastSeq" /> (the requested
///     position when the page is empty). <see cref="Truncated" /> is true when more rows follow.
/// </summary>
public sealed record ChangeBatch(IReadOnlyList<ChangeRow> Rows, long LastSeq, bool Truncated);

/// <summary>
///     A project's newest change-log rows, newest first. <see cref="LastSeq" /> is the highest row read (the requested
///     position
///     when none was); <see cref="OlderLeftOut" /> is true when older rows after that position were not read.
/// </summary>
public sealed record RecentChanges(IReadOnlyList<ChangeRow> Rows, long LastSeq, bool OlderLeftOut);

/// <summary>A note;<see cref="By" /> is the session, else the agent, of the write that created it.</summary>
public sealed record NoteView(long Id, string Text, DateTimeOffset CreatedAt, string? By);