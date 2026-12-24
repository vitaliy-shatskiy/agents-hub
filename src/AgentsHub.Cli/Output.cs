using System.Globalization;
using System.Text;
using AgentsHub.Contracts;
using AgentsHub.Formats;

namespace AgentsHub.Cli;

/// <summary>The TOON shapes the CLI prints (D80). Instants are UTC minutes; cut lists say what they left out.</summary>
public static class Output
{
    /// <summary>Notes (the latest) and links (the first) shown per task.</summary>
    public const int MaxShown = 50;

    private const string Title = "title";
    private const string Status = "status";

    public static string Ready(IReadOnlyList<TaskInfo> tasks)
    {
        return Toon.Table("ready", ["id", "p", "size", Title],
            [.. tasks.Select(t => Row(t.DisplayId, t.Priority, Size(t), t.Title))]);
    }

    public static string Tasks(IReadOnlyList<TaskInfo> tasks)
    {
        return Toon.Table("tasks", ["id", Status, "p", "size", Title],
            [.. tasks.Select(t => Row(t.DisplayId, t.Status, t.Priority, Size(t), t.Title))]);
    }

    public static string Closed(IReadOnlyList<TaskInfo> tasks)
    {
        return Toon.Table("closed", ["id", Status], [.. tasks.Select(t => Row(t.DisplayId, t.Status))]);
    }

    public static string Hits(IReadOnlyList<SearchHit> hits)
    {
        return Toon.Table("hits", ["id", Status, Title, "snippet"],
            [.. hits.Select(h => Row(h.DisplayId, h.Status, h.Title, h.Snippet))]);
    }

    /// <summary>Hits of tasks and facts (D34): a fact's title is its first line; <c>stale</c> = check it before relying on it.</summary>
    public static string Hits(IReadOnlyList<FindAllHit> hits)
    {
        return Toon.Table("hits", ["kind", "id", Title, "snippet", "stale"],
            [.. hits.Select(h => Row(h.Kind, h.Id, h.Title, h.Snippet, h.Stale))]);
    }

    public static string Projects(IReadOnlyList<ProjectInfo> projects)
    {
        return Toon.Table("projects", ["key", "name", "confirmed"],
            [.. projects.Select(p => Row(p.Key, p.Name, p.Confirmed))]);
    }

    /// <summary>The newest copy and the number of verified copies; <c>problems</c> only when the last attempt found any.</summary>
    public static string Backup(BackupReply reply)
    {
        var none = reply.LastPath.Length == 0;
        var text = Toon.Fields("backup",
        [
            ("last", none ? null : reply.LastPath), ("at", none ? null : Instant(reply.LastAtMs)),
            ("verified", reply.LastVerified),
            ("copies", reply.Copies)
        ]);
        return reply.Problems.Count == 0
            ? text
            : text + Toon.Table("problems", ["problem"], [.. reply.Problems.Select(p => Row(p))]);
    }

    /// <summary>Per task: <c>task:</c> fields, <c>notes</c>, <c>links</c> and, with <paramref name="explain" />, <c>blocked_by</c>.</summary>
    public static string Show(ShowReply reply, bool explain)
    {
        return string.Join('\n', reply.Items.Select(i => Item(i, explain)));
    }

    /// <summary>A task's changes, newest first: one row per changed field, one row with text for a change without fields.</summary>
    public static string History(HistoryReply reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        return Toon.Table("history", ["at", "by", "session", "field", "from", "to", "text"],
            [.. reply.Entries.SelectMany(HistoryRows)]);
    }

    private static IEnumerable<IReadOnlyList<object?>> HistoryRows(HistoryEntry e)
    {
        var at = Instant(e.At);
        var by = e.HasAgent ? e.Agent : null;
        var session = e.HasSession ? e.Session : null;
        var text = HistoryText(e);
        return e.Changes.Count == 0
            ? [Row(at, by, session, null, null, null, text)]
            : e.Changes.Select(c =>
                Row(at, by, session, c.Field, c.HasFrom ? c.From : null, c.HasTo ? c.To : null, text));
    }

    private static string? HistoryText(HistoryEntry e)
    {
        if (e.HasText)
            return e.Text;
        if (!string.Equals(e.Kind, "readiness", StringComparison.Ordinal))
            return null;
        return e.HasCause ? e.Op + " by " + e.Cause : e.Op;
    }

    public static long NumberOf(string displayId)
    {
        return long.Parse(displayId.AsSpan(displayId.LastIndexOf('-', StringComparison.Ordinal) + 1), CultureInfo.InvariantCulture);
    }

    private static string Item(ShowItem item, bool explain)
    {
        var t = item.Task;
        var id = t.DisplayId;
        var s = new StringBuilder(Toon.Fields("task", Fields(t)));
        var notes = item.Notes.Skip(Math.Max(0, item.Notes.Count - MaxShown)).ToList();
        s.Append(Toon.Table("notes", ["at", "by", "text"],
            [.. notes.Select(n => Row(Instant(n.CreatedAt), n.HasBy ? n.By : null, n.Text))]));
        if (item.Notes.Count > notes.Count)
            s.Append(CultureInfo.InvariantCulture,
                $"more: {item.Notes.Count - notes.Count} earlier notes not shown - aghub show {id} --json\n");
        var links = item.Links.Take(MaxShown).ToList();
        s.Append(Toon.Table("links", ["id", "from", "type", "to"],
            [.. links.Select(l => Row(l.Id, l.From, l.Type, l.To))]));
        if (item.Links.Count > links.Count)
            s.Append(CultureInfo.InvariantCulture,
                $"more: {item.Links.Count - links.Count} links not shown - aghub show {id} --json\n");
        if (explain)
            s.Append(Toon.Table("blocked_by", ["reason"], [.. item.BlockedBy.Select(b => Row(b))]));
        return s.ToString();
    }

    private static List<(string, object?)> Fields(TaskInfo t)
    {
        var f = new List<(string, object?)> { ("id", t.DisplayId), ("type", t.Type), ("status", t.Status) };
        if (t.IsBlocked)
            f.Add(("blocked", true));
        f.Add(("p", t.Priority));
        f.Add(("size", Size(t)));
        if (t.HasHours)
            f.Add(("hours",
                decimal.TryParse(t.Hours, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var h)
                    ? h
                    : t.Hours));
        f.Add(("title", t.Title));
        f.Add(("rev", t.Revision));
        if (t.Labels.Count > 0)
            f.Add(("labels", string.Join(' ', t.Labels)));
        if (t.HasClaimedBy)
            f.Add(("claimed_by", t.ClaimedBy));
        if (t.HasDeferUntil)
            f.Add(("defer", Instant(t.DeferUntil)));
        if (t.HasDueAt)
            f.Add(("due", Instant(t.DueAt)));
        if (t.HasClosedAt)
            f.Add(("closed", Instant(t.ClosedAt)));
        if (t.HasClosedReason)
            f.Add(("closed_reason", t.ClosedReason));
        if (t.HasExternalSystem)
            f.Add(("external", $"{t.ExternalSystem}:{t.ExternalId}"));
        f.Add(("created", Instant(t.CreatedAt)));
        f.Add(("updated", Instant(t.UpdatedAt)));
        if (t.HasDescription)
            f.Add(("description", t.Description));
        if (t.HasDesign)
            f.Add(("design", t.Design));
        if (t.HasAcceptance)
            f.Add(("acceptance", t.Acceptance));
        return f;
    }

    private static string? Size(TaskInfo t)
    {
        return t.HasSize ? t.Size : null;
    }

    private static DateTimeOffset Instant(long unixMs)
    {
        return DateTimeOffset.FromUnixTimeMilliseconds(unixMs);
    }

    private static IReadOnlyList<object?> Row(params object?[] cells)
    {
        return cells;
    }
}