using AgentsHub.Ubt;

namespace AgentsHub.Core.Graphql;

/// <param name="Kind">
///     task, note, label, link; readiness for a row that only flipped the derived blocked flag (<see cref="Op" /> blocked
///     or
///     unblocked).
/// </param>
/// <param name="Cause">For a readiness entry: the task whose change in the same write flipped the flag.</param>
/// <param name="Marker">undo or redo when an undo or redo wrote the row.</param>
public sealed record HistoryEntry(
    long Seq,
    string Kind,
    string Op,
    Provenance By,
    IReadOnlyList<FieldDiff> Changes,
    string? Text,
    string? Cause,
    string? Marker = null)
{
    internal static HistoryEntry Of(HistoryItem i)
    {
        return new HistoryEntry(i.Seq, i.Kind, i.Op, i.By, i.Changes, i.Text, i.Cause, i.Marker);
    }
}
