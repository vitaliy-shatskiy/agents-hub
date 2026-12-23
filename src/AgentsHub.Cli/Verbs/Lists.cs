using System.Globalization;
using AgentsHub.Formats;

namespace AgentsHub.Cli.Verbs;

/// <summary>Bounded TOON output (D16): cut rows and cells are stated with the command that shows them.</summary>
internal static class Lists
{
    public const int MaxShown = 50;
    public const int MaxCell = 80;

    public static string Bounded(string name, IReadOnlyList<string> fields, IReadOnlyList<IReadOnlyList<object?>> rows,
        string next)
    {
        return Toon.Table(name, fields, [.. rows.Take(MaxShown)])
               + (rows.Count > MaxShown
                   ? string.Create(CultureInfo.InvariantCulture,
                       $"more: {rows.Count - MaxShown} {name} not shown - {next}\n")
                   : "");
    }

    public static string Column(string name, string field, IEnumerable<string> items, string next)
    {
        return Bounded(name, [field], [.. items.Select(i => (IReadOnlyList<object?>)[i])], next);
    }

    /// <summary><paramref name="s" /> cut to at most <paramref name="max" /> characters at a text element, ending in <c>…</c>.</summary>
    public static string Truncate(string s, int max)
    {
        if (s.Length <= max)
            return s;
        var cut = 0;
        var e = StringInfo.GetTextElementEnumerator(s);
        while (e.MoveNext() && e.ElementIndex + e.GetTextElement().Length <= max - 1)
            cut = e.ElementIndex + e.GetTextElement().Length;
        return s[..cut] + "…";
    }

    /// <summary>Cuts long cells; <see cref="Note" /> then says so.</summary>
    public sealed class Cutter(string whole)
    {
        public bool Cut { get; private set; }

        public string Note =>
            Cut
                ? string.Create(CultureInfo.InvariantCulture,
                    $"note: values over {MaxCell} characters are cut with … - {whole} prints them whole\n")
                : "";

        public string? Cell(string? s)
        {
            if (s is null || s.Length <= MaxCell)
                return s;
            Cut = true;
            return Truncate(s, MaxCell);
        }
    }
}