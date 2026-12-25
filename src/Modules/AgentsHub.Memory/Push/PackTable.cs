using AgentsHub.Formats;

namespace AgentsHub.Memory.Push;

/// <summary>A pack's facts in one table that is never longer than its budget, the note under it included.</summary>
/// <param name="Text">The table and its note; empty when no row fits.</param>
/// <param name="Kept">The rows in the table, by their place among the offered ones.</param>
/// <param name="Cut">The ids shown without their why or with a shortened text.</param>
/// <param name="Truncated">A row was cut or left out.</param>
internal sealed record PackTable(string Text, IReadOnlyList<int> Kept, IReadOnlyList<string> Cut, bool Truncated)
{
    private static readonly string[] Fields = ["id", "class", "text", "why"];

    /// <summary>
    /// The rows in their order: one that does not fit loses its why, then its place; the last ones go until the note fits
    /// too.
    /// </summary>
    public static PackTable Of(IReadOnlyList<PackRow> offered, int chars)
    {
        var rows = new List<IReadOnlyList<object?>>();
        var kept = new List<int>();
        var cut = new List<string>();
        var left = new List<string>();
        for (var i = 0; i < offered.Count; i++)
        {
            var x = offered[i];
            IReadOnlyList<object?> row = [x.Id, x.Class, x.Text, x.Why];
            var rowCut = x.Cut;
            if (Table([.. rows, row]).Length > chars && x.Why is not null)
            {
                row = [x.Id, x.Class, x.Text, null];
                rowCut = true;
            }

            if (Table([.. rows, row]).Length > chars)
            {
                left.Add(x.Id);
                continue;
            }

            rows.Add(row);
            kept.Add(i);
            if (rowCut)
                cut.Add(x.Id);
        }

        var text = TextOf(rows, cut, left);
        while (kept.Count > 0 && text.Length > chars)
        {
            var last = offered[kept[^1]].Id;
            rows.RemoveAt(rows.Count - 1);
            kept.RemoveAt(kept.Count - 1);
            cut.Remove(last);
            left.Insert(0, last);
            text = TextOf(rows, cut, left);
        }

        return new PackTable(text, kept, cut, cut.Count > 0 || left.Count > 0);
    }

    private static string TextOf(List<IReadOnlyList<object?>> rows, List<string> cut, List<string> left)
    {
        return rows.Count == 0 ? "" : Table(rows) + FactPushService.Note(cut, left);
    }

    private static string Table(IReadOnlyList<IReadOnlyList<object?>> rows)
    {
        return Toon.Table(FactPushService.FactsTable, Fields, rows);
    }
}
