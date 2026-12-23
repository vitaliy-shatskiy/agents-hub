using System.Globalization;
using System.Reflection;
using System.Text.Json;
using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Ubt;

public sealed partial class UbtService
{
    private const int MaxHistoryLimit = 100;
    private const int MaxLinkLimit = 100;
    private const int MaxNoteLimit = 50;

    private static readonly string TaskLabelEntity = typeof(TaskLabel).GetCustomAttribute<LogEntityAttribute>()!.Name;
    private static readonly string LinkEntity = typeof(Link).GetCustomAttribute<LogEntityAttribute>()!.Name;

    /// <summary>Fields a diff leaves out: bookkeeping and the derived readiness flag.</summary>
    private static readonly HashSet<string> HiddenFields =
        new(["revision", "updatedAt", "isBlocked"], StringComparer.Ordinal);

    private static readonly HashSet<string> InstantFields =
        new(["createdAt", "updatedAt", "deferUntil", "dueAt", "closedAt"], StringComparer.Ordinal);

    public Task<HistoryPage> TaskHistoryAsync(TaskRef r, long? beforeSeq, int limit, string? field, AuthorKind? author,
        CancellationToken ct)
    {
        if (limit is < 1 or > MaxHistoryLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxHistoryLimit}");
        if (author is { } a)
            Defined(a);
        return ReadAsync(async (db, c) =>
        {
            var task = await FindAsync(db, r, c).ConfigureAwait(false);
            var sets = await HistorySetsAsync(db, task.Id, field is null, c).ConfigureAwait(false);
            var conn = Connection(db);
            var agent = author is null ? null : OwnerAgent;
            var notAgent = author == AuthorKind.Agent;
            var rows = await ChangeLogReader.RowsForAsync(conn, sets, beforeSeq, limit + 1, c, agent, notAgent, field)
                .ConfigureAwait(false);
            var total = await ChangeLogReader.CountForAsync(conn, sets, c, agent, notAgent, field)
                .ConfigureAwait(false);
            var items = await HistoryItemsAsync(db, [.. rows.Take(limit)], id => id == task.Id, c)
                .ConfigureAwait(false);
            return new HistoryPage(items, total, rows.Count > limit);
        }, ct);
    }

    public Task<TaskVersionView?> TaskSnapshotAsync(TaskRef r, DateTimeOffset at,
        IReadOnlyCollection<long>? visibleOrgs, CancellationToken ct)
    {
        return ReadAsync(async (db, c) =>
        {
            var task = await FindAsync(db, r, c).ConfigureAwait(false);
            var conn = Connection(db);
            var row = await ChangeLogReader.LatestAtAsync(conn, TaskEntity, task.Id, at, c).ConfigureAwait(false);
            if (row is null)
                return null;
            var then = ChangeLogReader.Materialize<TaskItem>(db.Model, row.After);
            var keys = await db.Projects.Select(p => new { p.Id, p.Key }).ToDictionaryAsync(p => p.Id, p => p.Key, c)
                .ConfigureAwait(false);

            var labels = new List<string>();
            var taskLabels = await db.TaskLabels.Where(x => x.TaskId == task.Id)
                .Join(db.Labels, x => x.LabelId, l => l.Id, (x, l) => new { x.Id, l.Name }).ToListAsync(c)
                .ConfigureAwait(false);
            foreach (var tl in taskLabels)
                if (await ChangeLogReader.LatestAtAsync(conn, TaskLabelEntity, tl.Id, at, c).ConfigureAwait(false) is
                    { } lr
                    && !ChangeLogReader.Materialize<TaskLabel>(db.Model, lr.After).IsRemoved)
                    labels.Add(tl.Name);

            // every link live then, readiness first, then the cap: a readiness link is never the one left out
            var live = new List<Link>();
            var candidates = await db.Links.Where(l => l.FromTaskId == task.Id || l.ToTaskId == task.Id)
                .OrderBy(l => l.Id).ToListAsync(c).ConfigureAwait(false);
            foreach (var l in candidates)
                if (await ChangeLogReader.LatestAtAsync(conn, LinkEntity, l.Id, at, c).ConfigureAwait(false) is { } lr
                    && !ChangeLogReader.Materialize<Link>(db.Model, lr.After).IsRemoved)
                    live.Add(l);
            var links = new List<TaskLinkVersion>();
            foreach (var l in live.OrderBy(l => LinkTypes.AffectsReadiness(l.Type) ? 0 : 1).ThenBy(l => l.Id)
                         .Take(MaxLinkLimit))
            {
                var outgoing = l.FromTaskId == task.Id;
                var otherId = outgoing ? l.ToTaskId : l.FromTaskId;
                // a link is written after both its ends exist, so the other end has a row at or before it
                var otherRow = await ChangeLogReader.LatestAtAsync(conn, TaskEntity, otherId, at, c)
                    .ConfigureAwait(false);
                var other = otherRow is null
                    ? await db.Tasks.SingleAsync(t => t.Id == otherId, c).ConfigureAwait(false)
                    : ChangeLogReader.Materialize<TaskItem>(db.Model, otherRow.After);
                var shown = IsVisible(other.OrgId, visibleOrgs);
                links.Add(new TaskLinkVersion(l.Id, l.Type, outgoing, DisplayId(keys[other.ProjectId], other.Number),
                    shown ? other.Title : null,
                    shown ? DisplayStatusOf(other) : null));
            }

            return (TaskVersionView?)new TaskVersionView(
                ToView(then, keys[then.ProjectId], [.. labels.Order(StringComparer.Ordinal)]), links, row.Seq);
        }, ct);
    }

    public Task<TaskLinkPage> TaskLinksAsync(TaskRef r, int limit, IReadOnlyCollection<long>? visibleOrgs,
        CancellationToken ct)
    {
        if (limit is < 1 or > MaxLinkLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxLinkLimit}");
        return ReadAsync(async (db, c) =>
        {
            var task = await FindAsync(db, r, c).ConfigureAwait(false);
            var live = db.Links.Where(l => !l.IsRemoved && (l.FromTaskId == task.Id || l.ToTaskId == task.Id));
            var total = await live.CountAsync(c).ConfigureAwait(false);
            var links = await live.OrderBy(l => ReadinessTypes.Contains(l.Type) ? 0 : 1).ThenBy(l => l.Id).Take(limit)
                .ToListAsync(c).ConfigureAwait(false);
            var otherIds = links.Select(l => l.FromTaskId == task.Id ? l.ToTaskId : l.FromTaskId).Distinct().ToList();
            var others = await db.Tasks.Where(t => otherIds.Contains(t.Id)).ToListAsync(c).ConfigureAwait(false);
            var views = (await ViewsAsync(db, others, c).ConfigureAwait(false)).ToDictionary(v => v.Id);
            var orgs = others.ToDictionary(t => t.Id, t => t.OrgId);
            return new TaskLinkPage([
                .. links.Select(l =>
                {
                    var other = l.FromTaskId == task.Id ? l.ToTaskId : l.FromTaskId;
                    return new TaskLinkView(l.Id, l.Type, l.FromTaskId == task.Id, views[other].DisplayId,
                        IsVisible(orgs[other], visibleOrgs) ? views[other] : null);
                })
            ], total);
        }, ct);
    }

    public Task<NotePage> NotesPageAsync(TaskRef r, long afterId, int limit, CancellationToken ct)
    {
        if (limit is < 1 or > MaxNoteLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxNoteLimit}");
        return ReadAsync(async (db, c) =>
        {
            var task = await FindAsync(db, r, c).ConfigureAwait(false);
            var notes = db.Notes.Where(n => n.TaskId == task.Id && !n.HiddenByUndo);
            var total = await notes.CountAsync(c).ConfigureAwait(false);
            var page = await notes.Where(n => n.Id > afterId).OrderBy(n => n.Id).Take(limit + 1).ToListAsync(c)
                .ConfigureAwait(false);
            var shown = page.Take(limit).ToList();
            var creates = await ChangeLogReader
                .CreatesAsync(Connection(db), NoteEntity, [.. shown.Select(n => n.Id)], c).ConfigureAwait(false);
            var by = creates.ToDictionary(x => x.EntityId, x => x.Session ?? x.Agent);
            return new NotePage(
                [.. shown.Select(n => new NoteView(n.Id, n.Text, n.CreatedAt, by.GetValueOrDefault(n.Id)))], total,
                page.Count > limit);
        }, ct);
    }

    /// <summary>A task of an organisation outside the caller's scope shows its display id only; null = every organisation.</summary>
    private static bool IsVisible(long orgId, IReadOnlyCollection<long>? visibleOrgs)
    {
        return visibleOrgs is null || visibleOrgs.Contains(orgId);
    }

    /// <summary>
    ///     The log sets of a task: its own rows and, unless only task rows are asked for, those of its notes, labels and links
    ///     (both
    ///     directions). Removal is a flag, so every id is still in its table.
    /// </summary>
    private static async Task<IReadOnlyList<(string Entity, IReadOnlyCollection<long> Ids)>> HistorySetsAsync(
        UbtDbContext db, long taskId, bool withRelated,
        CancellationToken ct)
    {
        List<(string, IReadOnlyCollection<long>)> sets = [(TaskEntity, [taskId])];
        if (!withRelated)
            return sets;
        sets.Add((NoteEntity,
            await db.Notes.Where(n => n.TaskId == taskId).Select(n => n.Id).ToListAsync(ct).ConfigureAwait(false)));
        sets.Add((TaskLabelEntity,
            await db.TaskLabels.Where(x => x.TaskId == taskId).Select(x => x.Id).ToListAsync(ct)
                .ConfigureAwait(false)));
        sets.Add((LinkEntity,
            await db.Links.Where(l => l.FromTaskId == taskId || l.ToTaskId == taskId).Select(l => l.Id).ToListAsync(ct)
                .ConfigureAwait(false)));
        return sets;
    }

    /// <summary><paramref name="isSelf"/> says which end of a link is the task being read; a link row from neither end reads as outgoing.</summary>
    private static async Task<IReadOnlyList<HistoryItem>> HistoryItemsAsync(UbtDbContext db,
        IReadOnlyList<ChangeRow> rows, Func<long, bool> isSelf,
        CancellationToken ct)
    {
        var docs = rows.ToDictionary(x => x.Seq, x => JsonDocument.Parse(x.After));
        try
        {
            var labelIds = rows.Where(x => x.Entity == TaskLabelEntity)
                .Select(x => docs[x.Seq].RootElement.GetProperty("labelId").GetInt64()).Distinct().ToList();
            var labelNames = await db.Labels.Where(l => labelIds.Contains(l.Id))
                .ToDictionaryAsync(l => l.Id, l => l.Name, ct).ConfigureAwait(false);
            var taskIds = rows.Where(x => x.Entity == LinkEntity)
                .SelectMany(x => new[]
                {
                    docs[x.Seq].RootElement.GetProperty("fromTaskId").GetInt64(),
                    docs[x.Seq].RootElement.GetProperty("toTaskId").GetInt64()
                })
                .ToList();
            var causes = await FlipCausesAsync(db, rows, ct).ConfigureAwait(false);
            taskIds = [.. taskIds.Concat(causes.Values.OfType<long>()).Distinct()];
            var display = await db.Tasks.Where(t => taskIds.Contains(t.Id))
                .Join(db.Projects, t => t.ProjectId, p => p.Id, (t, p) => new { t.Id, p.Key, t.Number })
                .ToDictionaryAsync(x => x.Id, x => DisplayId(x.Key, x.Number), ct).ConfigureAwait(false);
            var writes = rows.Select(x => x.WriteId).OfType<long>().Distinct().ToList();
            // rows of an undo or redo write carry its kind
            var markers = writes.Count == 0
                ? new Dictionary<long, string>()
                : (await db.Undos.Where(u => u.UndoWriteId != null && writes.Contains(u.UndoWriteId.Value))
                    .Select(u => new { u.UndoWriteId, u.Kind })
                    .ToListAsync(ct).ConfigureAwait(false)).DistinctBy(u => u.UndoWriteId)
                .ToDictionary(u => u.UndoWriteId!.Value, u => u.Kind);
            return
            [
                .. rows.Select(x => (causes.TryGetValue(x.Seq, out var cause)
                        ? new HistoryItem(x.Seq, "readiness",
                            docs[x.Seq].RootElement.GetProperty("isBlocked").GetBoolean() ? "blocked" : "unblocked",
                            ProvenanceOf(x), [], null, cause is { } c ? display.GetValueOrDefault(c) : null)
                        : HistoryItemOf(x, docs[x.Seq].RootElement, labelNames, display, isSelf))
                    with
                    {
                        Marker = x.WriteId is { } w ? markers.GetValueOrDefault(w) : null
                    })
            ];
        }
        finally
        {
            foreach (var d in docs.Values)
                d.Dispose();
        }
    }

    /// <summary>Readiness-only rows, each with the task whose change in the same write caused the flip; null when the write names none.</summary>
    private static async Task<IReadOnlyDictionary<long, long?>> FlipCausesAsync(UbtDbContext db,
        IReadOnlyList<ChangeRow> rows, CancellationToken ct)
    {
        var flips = rows.Where(IsFlipOnly).ToList();
        var result = flips.ToDictionary(r => r.Seq, _ => (long?)null);
        var writes = flips.Select(r => r.WriteId).OfType<long>().Distinct().ToList();
        if (writes.Count == 0)
            return result;
        var byWrite =
            (await ChangeLogReader.ByWritesAsync(Connection(db), writes, ct).ConfigureAwait(false)).ToLookup(r =>
                r.WriteId);
        foreach (var flip in flips.Where(r => r.WriteId is not null))
        {
            var same = byWrite[flip.WriteId].Where(r => r.Seq != flip.Seq).ToList();
            var link = same.Where(r => r.Entity == LinkEntity).Select(TasksOf)
                .FirstOrDefault(ends => ends.Contains(flip.EntityId));
            result[flip.Seq] = link is not null
                ? link.First(id => id != flip.EntityId)
                : same.Where(r =>
                        r.Entity == TaskEntity && r.EntityId != flip.EntityId && ChangesField(r.Changed, "status"))
                    .Select(r => (long?)r.EntityId).FirstOrDefault();
        }

        return result;
    }

    private static bool IsFlipOnly(ChangeRow r)
    {
        if (r.Entity != TaskEntity || r.Op != "update" || r.Changed is null)
            return false;
        using var doc = JsonDocument.Parse(r.Changed);
        var fields = doc.RootElement.EnumerateArray().Select(x => x.GetProperty("f").GetString()!).ToList();
        return fields.Contains("isBlocked") && fields.All(RecomputeFields.Contains);
    }

    private static bool ChangesField(string? changed, string field)
    {
        if (changed is null)
            return false;
        using var doc = JsonDocument.Parse(changed);
        return doc.RootElement.EnumerateArray().Any(x => x.GetProperty("f").GetString() == field);
    }

    private static HistoryItem HistoryItemOf(ChangeRow row, JsonElement after,
        IReadOnlyDictionary<long, string> labelNames, IReadOnlyDictionary<long, string> display,
        Func<long, bool> isSelf)
    {
        var by = new Provenance(row.At, row.Agent, row.Session, row.Account, row.Model, row.Tokens);
        var removed = after.TryGetProperty("isRemoved", out var flag) && flag.ValueKind == JsonValueKind.True;
        if (row.Entity == NoteEntity)
            return new HistoryItem(row.Seq, "note", ChangesField(row.Changed, "hiddenByUndo")
                ? after.GetProperty("hiddenByUndo").GetBoolean() ? "hidden" : "shown"
                : row.Op, by, [], after.GetProperty("text").GetString());
        if (row.Entity == TaskLabelEntity)
            return new HistoryItem(row.Seq, "label", row.Op, by, [],
                (removed ? "-" : "+") + labelNames.GetValueOrDefault(after.GetProperty("labelId").GetInt64(), "?"));
        if (row.Entity == LinkEntity)
        {
            var from = after.GetProperty("fromTaskId").GetInt64();
            var to = after.GetProperty("toTaskId").GetInt64();
            var type = after.GetProperty("type").GetString();
            var text = isSelf(to) && !isSelf(from)
                ? $"{display.GetValueOrDefault(from, "?")} {type}"
                : $"{type} {display.GetValueOrDefault(to, "?")}";
            return new HistoryItem(row.Seq, "link", row.Op, by, [], removed ? "- " + text : text);
        }

        return new HistoryItem(row.Seq, row.Entity, row.Op, by, Diffs(row.Changed, after), null);
    }

    /// <summary>Old values come from <c>Changed</c>, new ones from <c>After</c>.</summary>
    private static IReadOnlyList<FieldDiff> Diffs(string? changed, JsonElement after)
    {
        if (changed is null)
            return [];
        using var doc = JsonDocument.Parse(changed);
        var diffs = new List<FieldDiff>();
        foreach (var change in doc.RootElement.EnumerateArray())
        {
            var field = change.GetProperty("f").GetString()!;
            if (HiddenFields.Contains(field))
                continue;
            change.TryGetProperty("old", out var old);
            after.TryGetProperty(field, out var now);
            diffs.Add(new FieldDiff(field, Printed(field, old), Printed(field, now)));
        }

        return diffs;
    }

    private static string? Printed(string field, JsonElement v)
    {
        return v.ValueKind switch
        {
            JsonValueKind.Undefined or JsonValueKind.Null => null,
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number when InstantFields.Contains(field) =>
                DateTimeOffset.FromUnixTimeMilliseconds(v.GetInt64())
                    .ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            _ => v.GetRawText()
        };
    }

    private static string DisplayStatusOf(TaskItem t)
    {
        return t.IsBlocked && t.Status is ItemStatus.Open or ItemStatus.InProgress
            ? BlockedWord
            : ItemStatusConverter.ToText(t.Status);
    }
}