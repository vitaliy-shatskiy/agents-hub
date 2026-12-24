namespace AgentsHub.Ubt;

public sealed record Provenance(
    DateTimeOffset At,
    string? Agent,
    string? Session,
    string? Account,
    string? Model,
    long? Tokens);

/// <summary>A project without a <c>create</c> log row has <c>By</c> null and <c>At</c> from its oldest row.</summary>
public sealed record ProjectCreation(DateTimeOffset At, Provenance? By);

/// <summary>One field of one write, printed as the site shows it; text fields carry both values whole.</summary>
public sealed record FieldDiff(string Field, string? From, string? To);

/// <param name="Kind">task, note, label, link, or readiness (a row that only flipped the blocked flag).</param>
/// <param name="Text">A note's text, a label change or a link change.</param>
/// <param name="Cause">For readiness: the task whose change in the same write flipped the flag; null when the write names none.</param>
/// <param name="Marker"><c>undo</c>, <c>redo</c> or null.</param>
public sealed record HistoryItem(
    long Seq,
    string Kind,
    string Op,
    Provenance By,
    IReadOnlyList<FieldDiff> Changes,
    string? Text,
    string? Cause = null,
    string? Marker = null);

public sealed record HistoryPage(IReadOnlyList<HistoryItem> Items, int Total, bool HasMore);

/// <summary><c>Other</c> is null when that task's organisation is outside the caller's scope.</summary>
public sealed record TaskLinkView(long Id, string Type, bool Outgoing, string OtherDisplayId, TaskView? Other);

/// <summary>Title and status are null when the other task's organisation is outside the caller's scope.</summary>
public sealed record TaskLinkVersion(
    long Id,
    string Type,
    bool Outgoing,
    string OtherDisplayId,
    string? OtherTitle,
    string? OtherStatus);

/// <summary>A task as of an instant: its fields, the labels and links live then, the Seq of its last row at or before it.</summary>
public sealed record TaskVersionView(TaskView Task, IReadOnlyList<TaskLinkVersion> Links, long Seq);

public sealed record TaskLinkPage(IReadOnlyList<TaskLinkView> Links, int Total);

/// <param name="LastChange">The newest row that changed more than the readiness flag and timestamp, else the newest row.</param>
/// <param name="Versions">The task's own log rows.</param>
/// <param name="AgentTokens">Tokens of every related row not written by <c>owner</c>.</param>
public sealed record TaskProvenance(Provenance Created, Provenance LastChange, int Versions, long AgentTokens);

/// <param name="UntilSeq">The position the answer covers: the asked one, or the newest row when that is older.</param>
public sealed record ChangedTaskIds(IReadOnlyList<long> Ids, long UntilSeq, bool Truncated);

/// <param name="TaskDisplayId">The task the row belongs to (a note's, label's or link's task; a link's From).</param>
public sealed record ActivityItem(HistoryItem Change, string? TaskDisplayId, string ProjectKey);

public sealed record ActivityPage(IReadOnlyList<ActivityItem> Items, bool HasMore);

public sealed record NotePage(IReadOnlyList<NoteView> Notes, int Total, bool HasMore);