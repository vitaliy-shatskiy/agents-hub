using System.Text.Json;
using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Persistence;
using AgentsHub.Ubt.Readiness;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Ubt;

/// <summary>The undo planner: each change line is judged against the state after the newer steps of the same request.</summary>
public sealed partial class UbtService
{
    private const string CreateField = "@create";
    private const string RemovedField = "isRemoved";
    private const string StatusField = "status";

    /// <summary>Never reverted: bookkeeping and the derived readiness flag.</summary>
    private static readonly HashSet<string> NotReverted = new(["revision", "updatedAt", "isBlocked"],
        StringComparer.Ordinal);

    /// <summary>A status write's own fields follow the decision on the status.</summary>
    private static readonly string[] StatusUnit = ["closedAt", "closedReason", "claimedBy", "deferUntil"];

    private static readonly JsonSerializerOptions ChangeJson = new(JsonSerializerDefaults.Web);

    /// <summary>Newest first; <paramref name="confirmed"/> conflicts count as reverted for older steps. Redo plans only what the step's undo reverted.</summary>
    private static async Task<IReadOnlyList<PlannedStep>> PlanAsync(UbtDbContext db, UndoDirection dir,
        IReadOnlyList<long> writes,
        IReadOnlyDictionary<long, UndoRecord> undoneBy, IReadOnlySet<UndoFieldRef> confirmed, CancellationToken ct)
    {
        var conn = Connection(db);
        var rows =
            (await ChangeLogReader.ByWritesAsync(conn, writes, ct).ConfigureAwait(false)).ToLookup(r => r.WriteId);
        var sim = new UndoState(conn);
        var steps = new List<PlannedStep>();
        foreach (var write in writes)
        {
            var listed = dir == UndoDirection.Redo && undoneBy.TryGetValue(write, out var rec) ? Listed(rec) : null;
            var changes = new List<PlannedChange>();
            var stepRows = rows[write]
                .Where(r => UndoEntities.Contains(r.Entity) && r.Op != LogSchemaSync.Op && !IsFlipOnly(r)).ToList();
            // a task created here that someone else touched since is never undone, nor anything created with it
            var refused = new Dictionary<long, Provenance>();
            if (dir == UndoDirection.Undo)
                foreach (var create in stepRows.Where(r => r.Entity == TaskEntity && r.Op == "create"))
                    if (await TouchedByOthersAsync(db, create, ct).ConfigureAwait(false) is { } touch)
                        refused[create.EntityId] = touch;
            foreach (var row in stepRows)
                foreach (var unit in Units(row))
                    if (listed is null || listed.Contains(new UndoFieldRef(row.Entity, row.EntityId, unit.Key)))
                        changes.Add(await PlanChangeAsync(db, sim, dir, row, unit, confirmed, refused, ct)
                            .ConfigureAwait(false));
            var taskIds = changes.Select(c => TaskOfLine(c)).ToHashSet();
            // a step past the bulk cap is refused whole, so it leaves the stack instead of blocking it
            if (taskIds.Count > MaxBulk)
                changes =
                [
                    .. changes.Select(c => c with
                    {
                        Line = c.Line with
                        {
                            Conflict = true, Confirmable = false,
                            Reason = $"this change touches {taskIds.Count} tasks: at most {MaxBulk} in one undo"
                        }
                    })
                ];
            steps.Add(new PlannedStep(write, rows[write].First().At,
                await DisplayAsync(db, changes, ct).ConfigureAwait(false), taskIds));
        }

        return steps;
    }

    private static IReadOnlySet<UndoFieldRef> Listed(UndoRecord rec)
    {
        return JsonSerializer.Deserialize<List<UndoFieldRef>>(rec.Fields, ChangeJson)!.ToHashSet();
    }

    private static IEnumerable<Unit> Units(ChangeRow row)
    {
        if (row.Op == "create")
        {
            yield return new Unit(CreateField, UndoChangeKind.Create, []);
            yield break;
        }

        if (row.Op != "update" || row.Changed is null)
            yield break;
        using var doc = JsonDocument.Parse(row.Changed);
        var fields = doc.RootElement.EnumerateArray().Select(x => x.GetProperty("f").GetString()!)
            .Where(f => !NotReverted.Contains(f)).ToList();
        if (row.Entity == TaskEntity && fields.Contains(StatusField))
        {
            yield return new Unit(StatusField, UndoChangeKind.Status,
                [StatusField, .. fields.Where(StatusUnit.Contains)]);
            fields = [.. fields.Where(f => f != StatusField && !StatusUnit.Contains(f))];
        }

        foreach (var f in fields)
            yield return new Unit(f,
                f == RemovedField && row.Entity != TaskEntity ? UndoChangeKind.Removal : UndoChangeKind.Field, [f]);
    }

    private static async Task<PlannedChange> PlanChangeAsync(UbtDbContext db, UndoState sim, UndoDirection dir,
        ChangeRow row, Unit unit,
        IReadOnlySet<UndoFieldRef> confirmed, IReadOnlyDictionary<long, Provenance> refusedTasks, CancellationToken ct)
    {
        var after = Values(row.After);
        var old = OldValues(row.Changed);
        var current = await sim.GetAsync(row.Entity, row.EntityId, ct).ConfigureAwait(false);
        var target = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        string? reason = null;
        var conflict = false;
        var confirmable = true;
        Provenance? by = null;
        string? owner, now, result;
        if (unit.Kind == UndoChangeKind.Create)
        {
            var hide = dir == UndoDirection.Undo;
            (owner, now, result) = (hide ? "shown" : "hidden", Visible(row.Entity, current) ? "shown" : "hidden",
                hide ? "hidden" : "shown");
            if (hide && refusedTasks.TryGetValue(TaskOf(row), out var worked))
                (conflict, confirmable, by, reason) = (true, false, worked, "an agent has worked on this task since");
            else if (hide && row.Entity != TaskEntity &&
                     await TouchedByOthersAsync(db, row, ct).ConfigureAwait(false) is { } touch)
                (conflict, by, reason) = (true, touch, "changed by an agent since");
            target[CreateField] = Bool(!hide);
        }
        else
        {
            var key = unit.Key;
            var expect = dir == UndoDirection.Undo ? after.GetValueOrDefault(key) : old.GetValueOrDefault(key);
            var to = dir == UndoDirection.Undo ? old : after;
            foreach (var f in unit.Fields)
                target[f] = to.GetValueOrDefault(f);
            var cur = current.GetValueOrDefault(key);
            (owner, now, result) = (Printed(key, expect), Printed(key, cur), Printed(key, target[key]));
            // a status is judged with its claim: a release undone after another claim is a conflict
            var judged = unit.Kind == UndoChangeKind.Status
                ? unit.Fields.Where(f => f is StatusField or "claimedBy")
                : [key];
            var expected = dir == UndoDirection.Undo ? after : old;
            if (judged.Any(f => !SameValue(current.GetValueOrDefault(f), expected.GetValueOrDefault(f))))
            {
                conflict = true;
                by = await LastChangeAsync(db, row, key, ct).ConfigureAwait(false);
                reason = "changed since";
            }
        }

        if (await BlockedRestoreAsync(db, row, unit, target, ct).ConfigureAwait(false) is { } blocked)
            (conflict, confirmable, reason) = (true, false, blocked);
        var line = new UndoChange(row.Entity, row.EntityId, "", unit.Kind, unit.Key, null, owner, now, result, conflict,
            confirmable, reason, by);
        var applies = !conflict ||
                      (confirmable && confirmed.Contains(new UndoFieldRef(row.Entity, row.EntityId, unit.Key)));
        if (applies)
            sim.Set(row.Entity, row.EntityId,
                unit.Kind == UndoChangeKind.Create ? CreateTarget(row.Entity, target[CreateField]) : target);
        return new PlannedChange(line, row, target);
    }

    /// <summary>Whether a create's entity is shown now: a note not hidden, a link or label not removed, a task not dropped.</summary>
    private static bool Visible(string entity, IReadOnlyDictionary<string, JsonElement> state)
    {
        return entity == NoteEntity ? !IsTrue(state.GetValueOrDefault("hiddenByUndo"))
            : entity == TaskEntity ? state.GetValueOrDefault(StatusField) is { ValueKind: JsonValueKind.String } s &&
                                     s.GetString() != "dropped"
            : !IsTrue(state.GetValueOrDefault(RemovedField));
    }

    /// <summary>The fields a create's undo or redo leaves, for older steps of the same plan.</summary>
    private static Dictionary<string, JsonElement> CreateTarget(string entity, JsonElement shown)
    {
        var hidden = Bool(!IsTrue(shown));
        return entity == NoteEntity ? new Dictionary<string, JsonElement> { ["hiddenByUndo"] = hidden }
            : entity == TaskEntity ? new Dictionary<string, JsonElement>
            { [StatusField] = JsonSerializer.SerializeToElement(IsTrue(shown) ? "open" : "dropped") }
            : new Dictionary<string, JsonElement> { [RemovedField] = hidden };
    }

    /// <summary>
    /// The newest later change not made by the site, on the entity and, for a task, its notes, labels and links. Schema rows and
    /// readiness flips do not count.
    /// </summary>
    private static async Task<Provenance?> TouchedByOthersAsync(UbtDbContext db, ChangeRow row, CancellationToken ct)
    {
        var sets = row.Entity == TaskEntity
            ? await HistorySetsAsync(db, row.EntityId, true, ct).ConfigureAwait(false)
            : [(row.Entity, (IReadOnlyCollection<long>)[row.EntityId])];
        var later = await ChangeLogReader.RowsForAsync(Connection(db), sets, null, int.MaxValue, ct)
            .ConfigureAwait(false);
        var hit = later.FirstOrDefault(r =>
            r.Seq > row.Seq && r.Op != LogSchemaSync.Op && !IsFlipOnly(r) &&
            !ChangeLogReader.IsSiteOwner(r.Session, r.Agent));
        return hit is null ? null : ProvenanceOf(hit);
    }

    private static async Task<Provenance?> LastChangeAsync(UbtDbContext db, ChangeRow row, string field,
        CancellationToken ct)
    {
        var rows = await ChangeLogReader
            .RowsForAsync(Connection(db), [(row.Entity, [row.EntityId])], null, 1, ct, changedField: field)
            .ConfigureAwait(false);
        return rows.FirstOrDefault(r => r.Seq > row.Seq) is { } r ? ProvenanceOf(r) : null;
    }

    /// <summary>Why a revert cannot bring a link or label back (a live twin, a readiness cycle); null when it can.</summary>
    private static async Task<string?> BlockedRestoreAsync(UbtDbContext db, ChangeRow row, Unit unit,
        IReadOnlyDictionary<string, JsonElement> target,
        CancellationToken ct)
    {
        var restores = unit.Kind == UndoChangeKind.Removal
            ? !IsTrue(target[RemovedField])
            : unit.Kind == UndoChangeKind.Create && IsTrue(target[CreateField]);
        if (!restores)
            return null;
        if (row.Entity == LinkEntity)
        {
            var link = await db.Links.SingleAsync(l => l.Id == row.EntityId, ct).ConfigureAwait(false);
            if (await db.Links.AnyAsync(l => l.Id != link.Id && l.FromTaskId == link.FromTaskId &&
                                             l.ToTaskId == link.ToTaskId && l.Type == link.Type
                                             && !l.IsRemoved, ct).ConfigureAwait(false))
                return "the same link was added again since";
            if (LinkTypes.AffectsReadiness(link.Type) && link.IsRemoved)
            {
                var edges = await ReadinessEdgesAsync(db, ct).ConfigureAwait(false);
                if (ReadinessCalculator.WouldCreateCycle(edges, new Edge(link.FromTaskId, link.ToTaskId, link.Type)))
                    return "bringing the link back would make a dependency cycle";
            }
        }
        else if (row.Entity == TaskLabelEntity)
        {
            var tl = await db.TaskLabels.SingleAsync(x => x.Id == row.EntityId, ct).ConfigureAwait(false);
            if (await db.TaskLabels
                    .AnyAsync(x => x.Id != tl.Id && x.TaskId == tl.TaskId && x.LabelId == tl.LabelId && !x.IsRemoved,
                        ct).ConfigureAwait(false))
                return "the same label was added again since";
        }

        return null;
    }

    private static long TaskOfLine(PlannedChange c)
    {
        return TaskOf(c.Row);
    }

    private static long TaskOf(ChangeRow row)
    {
        if (row.Entity == TaskEntity)
            return row.EntityId;
        using var doc = JsonDocument.Parse(row.After);
        return doc.RootElement.GetProperty(row.Entity == LinkEntity ? "fromTaskId" : "taskId").GetInt64();
    }

    private static async Task<IReadOnlyList<PlannedChange>> DisplayAsync(UbtDbContext db, List<PlannedChange> changes,
        CancellationToken ct)
    {
        var ids = changes.Select(TaskOfLine).Concat(changes.Where(c => c.Row.Entity == LinkEntity)
                .Select(c => Values(c.Row.After)["toTaskId"].GetInt64()))
            .Distinct().ToList();
        var display = await db.Tasks.Where(t => ids.Contains(t.Id)).Join(db.Projects, t => t.ProjectId, p => p.Id,
                (t, p) => new { t.Id, p.Key, t.Number })
            .ToDictionaryAsync(x => x.Id, x => DisplayId(x.Key, x.Number), ct).ConfigureAwait(false);
        var labelIds = changes.Where(c => c.Row.Entity == TaskLabelEntity)
            .Select(c => Values(c.Row.After)["labelId"].GetInt64()).Distinct().ToList();
        var labels = await db.Labels.Where(l => labelIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name, ct)
            .ConfigureAwait(false);
        return
        [
            .. changes.Select(c => c with
            {
                Line = c.Line with { TaskDisplayId = display[TaskOfLine(c)], Text = LineText(c, display, labels) }
            })
        ];
    }

    private static string LineText(PlannedChange c, IReadOnlyDictionary<long, string> display,
        IReadOnlyDictionary<long, string> labels)
    {
        var after = Values(c.Row.After);
        var what = c.Row.Entity switch
        {
            "note" => "note \"" + after["text"].GetString() + "\"",
            "task-label" => "label " + labels.GetValueOrDefault(after["labelId"].GetInt64(), "?"),
            "link" => "link " + after["type"].GetString() + " " +
                      display.GetValueOrDefault(after["toTaskId"].GetInt64(), "?"),
            _ => "task \"" + after["title"].GetString() + "\""
        };
        return c.Line.Kind switch
        {
            UndoChangeKind.Create => "created " + what,
            UndoChangeKind.Removal => (IsTrue(after[RemovedField]) ? "removed " : "added ") + what,
            _ =>
                $"{c.Line.Field} {Printed(c.Line.Field, OldValues(c.Row.Changed).GetValueOrDefault(c.Line.Field)) ?? "none"} -> "
                + (Printed(c.Line.Field, after.GetValueOrDefault(c.Line.Field)) ?? "none")
        };
    }

    private static Dictionary<string, JsonElement> Values(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.Ordinal);
    }

    private static Dictionary<string, JsonElement> OldValues(string? changed)
    {
        if (changed is null)
            return new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(changed);
        return doc.RootElement.EnumerateArray().ToDictionary(x => x.GetProperty("f").GetString()!,
            x => x.TryGetProperty("old", out var o) ? o.Clone() : default, StringComparer.Ordinal);
    }

    private static bool SameValue(JsonElement a, JsonElement b)
    {
        return IsNull(a) ? IsNull(b) : !IsNull(b) && JsonElement.DeepEquals(a, b);
    }

    private static bool IsNull(JsonElement v)
    {
        return v.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null;
    }

    private static bool IsTrue(JsonElement v)
    {
        return v.ValueKind == JsonValueKind.True;
    }

    private static JsonElement Bool(bool b)
    {
        return JsonSerializer.SerializeToElement(b);
    }

    /// <summary>A planned change: its line, the log row it reverts and the column values the revert writes.</summary>
    private sealed record PlannedChange(
        UndoChange Line,
        ChangeRow Row,
        IReadOnlyDictionary<string, JsonElement> Target);

    private sealed record PlannedStep(
        long WriteId,
        DateTimeOffset At,
        IReadOnlyList<PlannedChange> Changes,
        IReadOnlySet<long> TaskIds);

    private sealed record Unit(string Key, UndoChangeKind Kind, IReadOnlyList<string> Fields);

    /// <summary>Each entity's newest logged state, overlaid by the plan's reverts.</summary>
    private sealed class UndoState(SqliteConnection conn)
    {
        private readonly Dictionary<(string, long), Dictionary<string, JsonElement>> _state = [];

        public async Task<IReadOnlyDictionary<string, JsonElement>> GetAsync(string entity, long id,
            CancellationToken ct)
        {
            if (!_state.TryGetValue((entity, id), out var s))
            {
                var rows = await ChangeLogReader.StatesAtAsync(conn, entity, [id], DateTimeOffset.MaxValue, ct)
                    .ConfigureAwait(false);
                s = rows.TryGetValue(id, out var row)
                    ? Values(row.After)
                    : new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                _state[(entity, id)] = s;
            }

            return s;
        }

        public void Set(string entity, long id, IReadOnlyDictionary<string, JsonElement> values)
        {
            var s = _state[(entity, id)];
            foreach (var (k, v) in values)
                s[k] = v;
        }
    }
}