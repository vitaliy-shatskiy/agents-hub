namespace AgentsHub.Memory;

public sealed record FactProvenance(DateTimeOffset At, string? Agent, string? Session);

/// <summary>One field a row changed: the old value and the new, as the site prints them (instants ISO 8601).</summary>
public sealed record FactFieldDiff(string Field, string? From, string? To);

public sealed record FactHistoryItem(
    long Seq,
    string Op,
    FactProvenance By,
    IReadOnlyList<FactFieldDiff> Changes,
    long FactId);

public sealed record FactHistoryPage(IReadOnlyList<FactHistoryItem> Items, bool HasMore, int Total);

/// <summary><c>Older</c>: the superseded facts, oldest first; <c>Newer</c>: the successors up to the live one. <c>Capped</c>: either side was cut.</summary>
public sealed record FactChain(IReadOnlyList<FactView> Older, IReadOnlyList<FactView> Newer, bool Capped);

/// <summary>Ids ascending, complete up to <c>UntilSeq</c>; <c>Truncated</c> when the cap stopped the read earlier.</summary>
public sealed record ChangedFactIds(IReadOnlyList<long> FactIds, long UntilSeq, bool Truncated);

/// <summary>How a back-flow conflict is resolved (D149). A retired hub fact allows keep-file or retire-again; a dropped file fact or a notice, keep-file.</summary>
public enum ConflictChoice
{
    KeepFile,
    UseDatabase,
    RetireAgain
}