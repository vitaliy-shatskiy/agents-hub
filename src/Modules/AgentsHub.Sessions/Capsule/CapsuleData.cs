namespace AgentsHub.Sessions;

/// <summary>Everything a capsule shows, already selected and ordered; CapsuleBuilder only renders and trims.</summary>
/// <param name="ProjectKey">Null outside every registered repository: only Mine, the pointers and Hint show.</param>
/// <param name="Since">When the change at the project's capsule mark was written; null before the first
///     capsule.</param>
/// <param name="Unacked">This session's placeholder mappings not yet acknowledged.</param>
/// <param name="OlderChanges">True when changes older than Changed were left out of it.</param>
public sealed record CapsuleData(
    string? ProjectKey,
    DateTimeOffset? Since,
    DateTimeOffset Generated,
    IReadOnlyList<ChangedLine> Changed,
    IReadOnlyList<MineLine> Mine,
    IReadOnlyList<ReadyLine> Ready,
    IReadOnlyList<WorktreeLine> Worktrees,
    IReadOnlyList<IdLine> Unacked,
    long LastSeq,
    string? Hint,
    bool OlderChanges = false)
{
    /// <summary>
    ///     The standing facts the session sees, by fact id; rendered first, in their own part of the budget.
    /// </summary>
    public IReadOnlyList<StandingLine> Standing { get; init; } = [];

    public int StandingUnread { get; init; }
}

public sealed record StandingLine(string Id, string Text, bool Stale = false);

/// <summary>A change since the mark; By is "s:" plus the first 8 characters of the session, else the agent.</summary>
public sealed record ChangedLine(string Id, string What, string? By);

public sealed record MineLine(string Id, string Status, string? By, string Title);

public sealed record ReadyLine(string Id, string P, string? Size, string Title);

/// <summary>A worktree; Task is the display id its branch name refers to, if any.</summary>
public sealed record WorktreeLine(string Path, string Branch, string? Task);

public sealed record IdLine(string Placeholder, string Id);