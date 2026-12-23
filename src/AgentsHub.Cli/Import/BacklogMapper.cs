using System.Globalization;
using System.Text.RegularExpressions;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Import;

namespace AgentsHub.Cli.Import;

/// <summary>Maps <c>backlog.jsonl</c> rows and open threads to hub tasks.</summary>
public static partial class BacklogMapper
{
    public const string BacklogSystem = "backlog";
    public const string ThreadsSystem = "open-threads";
    public const string ImportedReason = "imported from backlog";
    private const string NeedsOwner = "needs-owner";
    private const string Done = "done";
    private const int MaxTitle = 80;

    /// <summary>
    ///     One task per row, then one per thread. A repeated id keeps its number on the first <c>done</c> row (else the
    ///     first); other rows get the next numbers after the file's largest id, in file order, then the threads. A non-done
    ///     twin of a done row imports as dropped with a <c>duplicates</c> link; a second done twin gets <c>related</c>.
    /// </summary>
    /// <param name="projectKey">The project the rows go to; it names the numbered twin in a dropped twin's closed reason.</param>
    /// <exception cref="InvalidDataException">
    ///     A status other than open, watch, decision or done, or a <c>closed</c> date that is not
    ///     <c>YYYY-MM-DD</c>, naming the line.
    /// </exception>
    public static IReadOnlyList<ImportRow> Map(IReadOnlyList<BacklogRow> rows, IReadOnlyList<OpenThread> threads,
        string projectKey)
    {
        var byId = rows.Where(r => r.Id is not null).GroupBy(r => r.Id!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());
        var holders = byId.ToDictionary(g => g.Key, g => g.Value.FirstOrDefault(r => string.Equals(r.Status, Done, StringComparison.Ordinal)) ?? g.Value[0]);
        var next = rows.Select(r => r.Id ?? 0).DefaultIfEmpty(0).Max() + 1;
        var result = new List<ImportRow>(rows.Count + threads.Count);
        foreach (var r in rows)
        {
            var holder = r.Id is { } id ? holders[id] : null;
            var numbered = ReferenceEquals(holder, r);
            var row = Row(r, numbered ? r.Id!.Value : next++, numbered || holder is null ? null : holder);
            result.Add(holder is { Status: Done } && !numbered ? Twin(row, r, holder, projectKey) : row);
        }

        foreach (var (t, i) in threads.Select((t, i) => (t, i + 1)))
            result.Add(new ImportRow(next++, ThreadsSystem, Number(i), "Task", ItemStatus.Open, TitleOf(t.Text, i),
                t.Text, null, null, null, [], [], []));
        return result;
    }

    /// <summary>
    ///     A row on its own; <paramref name="holder" /> is the row holding its repeated id, which makes the external id
    ///     <c>&lt;id&gt;~&lt;line&gt;</c>.
    /// </summary>
    private static ImportRow Row(BacklogRow r, int number, BacklogRow? holder)
    {
        (ItemStatus Status, string Type, string[] Labels) kind = r.Status switch
        {
            "open" => (ItemStatus.Open, "Task", []),
            "watch" => (ItemStatus.Watch, "Task", []),
            Done => (ItemStatus.Done, "Task", []),
            "decision" => (ItemStatus.Waiting, "Decision", [NeedsOwner]),
            _ => throw new InvalidDataException(
                $"line {r.Line}: status '{r.Status}' is not open, watch, decision or done")
        };
        var (status, type, labels) = kind;
        var done = status == ItemStatus.Done;
        TaskSize? size = r.Size is "XS" or "S" or "M" or "L" ? Enum.Parse<TaskSize>(r.Size) : null;
        // the text the status does not show is kept as a note, never dropped
        var (description, other, otherKey) =
            done ? (r.Archived ?? r.Item, r.Item, "item") : (r.Item ?? r.Archived, r.Archived, "archived");
        List<string> notes = [];
        Add("context", r.Context);
        Add("where", r.Where);
        Add("lead", r.Lead is null ? null : string.Join("; ", r.Lead));
        Add("struck", Struck(r.Struck));
        Add("size", SizeNote(r.Size, size));
        Add(otherKey, string.Equals(description, other, StringComparison.Ordinal) ? null : other);
        return new ImportRow(number, BacklogSystem, ExternalId(r, holder), type, status,
            TitleOf(r.Item ?? r.Archived ?? "", r.Line), description, size,
            done ? ClosedAt(r) : null, done ? ImportedReason : null, labels, notes, []);

        void Add(string key, string? value)
        {
            if (value is not null)
                notes.Add($"{key}: {value}");
        }
    }

    /// <summary><c>L&lt;line&gt;</c> without an id, <c>&lt;id&gt;</c> for its holder, <c>&lt;id&gt;~&lt;line&gt;</c> for a repeat.</summary>
    private static string ExternalId(BacklogRow r, BacklogRow? holder)
    {
        if (r.Id is not { } id)
            return $"L{Number(r.Line)}";
        return holder is null ? Number(id) : $"{Number(id)}~{Number(r.Line)}";
    }

    private static string? Struck(bool? struck)
    {
        if (struck is null)
            return null;
        return struck.Value ? "true" : "false";
    }

    /// <summary>The size text a known size does not carry; a dash or blank means "no size" and gives no note.</summary>
    private static string? SizeNote(string? text, TaskSize? size)
    {
        return size is null && text?.Trim().Trim('—', '-').Trim().Length > 0 ? text : null;
    }

    private static ImportRow Twin(ImportRow row, BacklogRow r, BacklogRow holder, string projectKey)
    {
        return string.Equals(r.Status, Done, StringComparison.Ordinal)
            ? row with { Links = [("related", holder.Id!.Value)] }
            : row with
            {
                Status = ItemStatus.Dropped,
                Labels = [],
                ClosedAt = ClosedAt(holder),
                ClosedReason = $"superseded: duplicate backlog row, see {projectKey}-{Number(holder.Id!.Value)}",
                Links = [("duplicates", holder.Id.Value)]
            };
    }

    private static DateTimeOffset? ClosedAt(BacklogRow r)
    {
        if (r.Closed is null)
            return null;
        if (!DateTime.TryParseExact(r.Closed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None,
                out var day))
            throw new InvalidDataException($"line {r.Line}: closed '{r.Closed}' is not YYYY-MM-DD");
        return new DateTimeOffset(day, TimeSpan.Zero);
    }

    /// <summary>
    ///     The title: a leading <c>**...**</c> span, else the first sentence, without a leading <c>#&lt;digits&gt;</c> and
    ///     markdown markers (<c>snake_case</c>, <c>2 * 3</c> and URLs stay), cut to 80 characters at a word boundary;
    ///     nothing left gives <c>(untitled L&lt;line&gt;)</c>.
    /// </summary>
    /// <remarks>A pure function of its arguments: <c>import verify</c> derives the title again and compares.</remarks>
    public static string TitleOf(string text, int line)
    {
        var s = text.Trim();
        var end = s.StartsWith("**", StringComparison.Ordinal) ? s.IndexOf("**", 2, StringComparison.Ordinal) : -1;
        var head = LeadingNumber().Replace(end > 2 ? Collapse(s[2..end]) : FirstSentence(s), "");
        head = Collapse(Emphasis().Replace(head.Replace("`", "", StringComparison.Ordinal),
            m => m.Groups["url"].Success ? m.Value : ""));
        return head.Length == 0 ? $"(untitled L{Number(line)})" : Cut(head);
    }

    internal static string Collapse(string s)
    {
        return Whitespace().Replace(s, " ").Trim();
    }

    private static string FirstSentence(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] is '\n' or '\r')
                return s[..i];
            if (s[i] is '.' or '?' or '!' && i + 1 < s.Length && s[i + 1] == ' ')
                return s[..(i + 1)];
        }

        return s;
    }

    private static string Cut(string s)
    {
        if (s.Length <= MaxTitle)
            return s;
        var head = s[..(MaxTitle - 1)];
        var space = head.LastIndexOf(' ', StringComparison.Ordinal);
        if (space > 0)
            return head[..space].TrimEnd() + "…";
        // one long word: cut at the limit, never through a surrogate pair
        return (char.IsHighSurrogate(head[^1]) ? head[..^1] : head) + "…";
    }

    private static string Number(int n)
    {
        return n.ToString(CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"^#\d+\s*", RegexOptions.NonBacktracking)]
    private static partial Regex LeadingNumber();

    /// <summary>
    ///     A <c>*</c> or <c>_</c> that opens or closes a word; a run of two or more goes whole. A URL is matched first (group
    ///     <c>url</c>) and kept.
    /// </summary>
    [GeneratedRegex(
        @"(?<url>\b[A-Za-z][A-Za-z0-9+.-]*://[^\s*]+)|(?<![\p{L}\p{N}])[*_](?=\S)|(?<=\S)[*_](?![\p{L}\p{N}])",
        RegexOptions.None, EmphasisTimeoutMs)]
    private static partial Regex Emphasis();

    // lookarounds rule out NonBacktracking: a timeout fails the import loudly (MA0009)
    private const int EmphasisTimeoutMs = 2000;

    [GeneratedRegex(@"\s+", RegexOptions.NonBacktracking)]
    private static partial Regex Whitespace();
}