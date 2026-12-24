using System.Globalization;
using System.Text;
using AgentsHub.Contracts;
using AgentsHub.Formats;

namespace AgentsHub.Sessions;

/// <summary>Renders a capsule as TOON within a character budget (D58, D82).</summary>
public static class CapsuleBuilder
{
    /// <summary>The capsule's hard cap in characters (D58).</summary>
    public const int Budget = CapsuleLimits.Cap;

    /// <summary>
    ///     Room a session-start capsule leaves so the hook can print it cached behind a stale line within Budget.
    /// </summary>
    public const int StaleReserve = CapsuleLimits.StaleReserve;

    private const string NoProject = "-";
    private const string Pointers = "aghub show <id> | aghub find \"<q>\" | aghub ready";

    /// <summary>The most used verbs, one line after the sections that is never trimmed.</summary>
    public const string Verbs = "add · note · close · claim · release · show · find";

    /// <summary>The most characters the standing facts take; what they leave goes to the other sections.</summary>
    public const int StandingBudget = 900;

    public const int StandingCell = 200;

    private const int StandingMoreIds = 10;

    private const string StalePrefix = "check: ";
    private const string Ellipsis = "…";
    private static readonly string[] StandingFields = ["id", "text"];

    /// <summary>
    /// Over budget, the last row of the bottom-most non-empty section goes first; header, verbs and hint are never
    /// removed, so a smaller budget is exceeded.
    /// Standing facts come first in their own part of the budget, so a capsule without them reads the same.
    /// </summary>
    public static CapsuleResult Build(CapsuleData d, int budget = Budget)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(budget);
        var header = Toon.Fields("capsule",
            [("project", d.ProjectKey ?? NoProject), ("since", d.Since), ("generated", d.Generated)]);
        var hint = Toon.Line("verbs", Verbs) + "\n" + (d.Hint is null ? "" : Toon.Line("hint", d.Hint) + "\n");
        var (standing, truncated) = Standing(d.Standing, d.StandingUnread,
            Math.Min(StandingBudget, Math.Max(0, budget - header.Length - hint.Length)));
        header += standing;
        var sections = Sections(d);
        var shown = sections.Select(s => s.Rows.Count).ToArray();
        var text = Render(header, sections, shown, hint);
        while (text.Length > budget && Array.FindLastIndex(shown, n => n > 0) is var last and >= 0)
        {
            shown[last]--;
            truncated = true;
            text = Render(header, sections, shown, hint);
        }

        return new CapsuleResult(text, d.ProjectKey, d.LastSeq, truncated);
    }

    /// <summary>
    /// The standing facts table within budget characters, the note naming what was cut or left out included.
    /// A row that does not fit is skipped and a later, shorter one may still fit.
    /// </summary>
    /// <returns>The lines, and whether any fact was cut or left out.</returns>
    public static (string Text, bool Truncated) Standing(IReadOnlyList<StandingLine> facts, int unread, int budget)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (facts.Count == 0)
            return ("", false);
        var cells = facts.Select(f =>
        {
            var whole = (f.Stale ? StalePrefix : "") + string.Join(" / ",
                f.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            return (f.Id, Text: Cut(whole, StandingCell), IsCut: whole.Length > StandingCell);
        }).ToList();
        var rows = new List<IReadOnlyList<object?>>();
        var cut = new List<string>();
        var left = new List<string>();
        var table = "";
        for (var i = 0; i < cells.Count; i++)
        {
            var x = cells[i];
            var next = Toon.Table("standing", StandingFields, [.. rows, Row(x.Id, x.Text)]);
            // a row is taken only with room for the note that would name every later fact as left out
            var note = Note("more", x.IsCut ? [.. cut, x.Id] : cut, [.. left, .. cells.Skip(i + 1).Select(c => c.Id)],
                unread);
            if (next.Length + note.Length > budget)
            {
                left.Add(x.Id);
                continue;
            }

            rows.Add(Row(x.Id, x.Text));
            table = next;
            if (x.IsCut)
                cut.Add(x.Id);
        }

        if (rows.Count > 0)
            return (table + Note("more", cut, left, unread), cut.Count > 0 || left.Count > 0 || unread > 0);
        var alone = Note("standing", cut, left, unread);
        return (alone.Length <= budget ? alone : "", true);
    }

    private static string Note(string key, IReadOnlyList<string> cut, IReadOnlyList<string> left, int unread)
    {
        var uncounted = Math.Max(0, left.Count - StandingMoreIds) + unread;
        if (cut.Count == 0 && left.Count == 0 && uncounted == 0)
            return "";
        var parts = new List<string>(2);
        if (left.Count > 0 || uncounted > 0)
            parts.Add(string.Join(' ',
                          left.Take(StandingMoreIds)
                              .Append(uncounted > 0
                                  ? string.Create(CultureInfo.InvariantCulture, $"+{uncounted}")
                                  : null).OfType<string>())
                      + " not shown");
        if (cut.Count > 0)
            parts.Add(string.Join(' ', cut) + " cut");
        return Toon.Line(key,
            string.Join("; ", parts) + " - aghub fact show <id>" +
            (uncounted > 0 ? " | aghub fact list --kind standing" : "")) + "\n";
    }

    // cuts between text elements, so a surrogate pair or emoji sequence is never split
    private static string Cut(string s, int at)
    {
        if (s.Length <= at)
            return s;
        var keep = 0;
        var e = StringInfo.GetTextElementEnumerator(s);
        while (e.MoveNext() && e.ElementIndex + ((string)e.Current).Length <= at - Ellipsis.Length)
            keep = e.ElementIndex + ((string)e.Current).Length;
        return string.Concat(s.AsSpan(0, keep), Ellipsis);
    }

    private static List<Section> Sections(CapsuleData d)
    {
        var mine = new Section("mine", ["id", "status", "by", "title"],
            [.. d.Mine.Select(x => Row(x.Id, x.Status, x.By, x.Title))]);
        var pointers = new Section("pointers", null, [Row(Pointers)]);
        if (d.ProjectKey is null)
            return [mine, pointers];
        return
        [
            new Section("changed", ["id", "what", "by"], [.. d.Changed.Select(x => Row(x.Id, x.What, x.By))],
                d.OlderChanges ? "older changes not shown" : null),
            mine,
            new Section("ready", ["id", "p", "size", "title"],
                [.. d.Ready.Select(x => Row(x.Id, x.P, x.Size, x.Title))]),
            new Section("worktrees", ["path", "branch", "task"],
                [.. d.Worktrees.Select(x => Row(x.Path, x.Branch, x.Task))]),
            new Section("ids", ["placeholder", "id"], [.. d.Unacked.Select(x => Row(x.Placeholder, x.Id))]),
            pointers
        ];
    }

    private static IReadOnlyList<object?> Row(params object?[] cells)
    {
        return cells;
    }

    private static string Render(string header, IReadOnlyList<Section> sections, IReadOnlyList<int> shown, string hint)
    {
        var s = new StringBuilder(header);
        for (var i = 0; i < sections.Count; i++)
        {
            var (section, n) = (sections[i], shown[i]);
            if (n == 0)
                continue;
            if (section.Fields is null)
            {
                s.Append(Toon.Line(section.Name, section.Rows[0][0])).Append('\n');
                continue;
            }

            s.Append(Toon.Table(section.Name, section.Fields, [.. section.Rows.Take(n)]));
            string?[] more =
            [
                n < section.Rows.Count
                    ? string.Create(CultureInfo.InvariantCulture, $"{section.Rows.Count - n} not shown")
                    : null,
                section.Left
            ];
            if (more.Any(m => m is not null))
                s.Append(Toon.Line("more", string.Join(", ", more.OfType<string>()))).Append('\n');
        }

        return s.Append(hint).ToString();
    }

    /// <summary>
    ///     A tabular section, or the pointers line when Fields is null; Left says what was left out before rendering.
    /// </summary>
    private sealed record Section(
        string Name,
        IReadOnlyList<string>? Fields,
        IReadOnlyList<IReadOnlyList<object?>> Rows,
        string? Left = null);
}