using System.Text.Json;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.Sessions;

public sealed partial class SessionService
{
    private const string CreateOp = "create";

    /// <summary>
    ///     The latest row per entity, newest first; project, label and needs-owner task rows are left out.
    /// </summary>
    private async Task<(IReadOnlyList<(long Seq, ChangedLine Line)> Lines, bool Cut)> ChangedAsync(
        IReadOnlyList<ChangeRow> feed, HashSet<long> hidden,
        CancellationToken ct)
    {
        var latest = feed
            // a migration's reshaping row is no change anyone made
            .Where(r => (Is(r.Entity, TaskEntity) || Is(r.Entity, NoteEntity) || Is(r.Entity, LinkEntity)) &&
                        !Is(r.Op, LogSchemaSync.Op))
            .Select(r => (Row: r, After: JsonSerializer.Deserialize<JsonElement>(r.After)))
            .Where(x => !hidden.Contains(TaskOf(x.Row, x.After)))
            .GroupBy(x => (x.Row.Entity, x.Row.EntityId))
            .Select(g => g.MaxBy(x => x.Row.Seq))
            .OrderByDescending(x => x.Row.Seq)
            .ToList();
        var rows = latest.Take(ChangedLimit).ToList();
        var display = new Dictionary<long, string>();
        var lines = new List<(long Seq, ChangedLine Line)>(rows.Count);
        foreach (var (row, after) in rows)
        {
            var id = await DisplayIdAsync(TaskOf(row, after), display, ct).ConfigureAwait(false);
            var what = Is(row.Entity, LinkEntity) && Is(row.Op, CreateOp)
                ? $"link {after.GetProperty(Camel(nameof(Link.Type))).GetString()} " +
                  await DisplayIdAsync(after.GetProperty(Camel(nameof(Link.ToTaskId))).GetInt64(), display, ct)
                      .ConfigureAwait(false)
                : What(row, after);
            lines.Add((row.Seq, new ChangedLine(id, what, By(row.Session, row.Agent))));
        }

        return (lines, latest.Count > rows.Count);
    }

    private static string What(ChangeRow row, JsonElement after)
    {
        if (Is(row.Op, CreateOp))
            return Is(row.Entity, NoteEntity)
                ? "note"
                : $"new {after.GetProperty(Camel(nameof(TaskItem.Type))).GetString()} {after.GetProperty(Camel(nameof(TaskItem.Priority))).GetString()}";
        var changed = Changed(row);
        if (Is(row.Entity, TaskEntity) && changed.TryGetValue(StatusField, out var old))
            return $"status {old}->{after.GetProperty(StatusField).GetString()}";
        if (Is(row.Entity, TaskEntity) && changed.ContainsKey(BlockedField))
            return after.GetProperty(BlockedField).GetBoolean() ? "blocked" : "unblocked";
        var fields = changed.Keys.Where(f => !Is(f, UpdatedField)).ToList();
        return fields.Count == 0 ? "edited" : "edited " + string.Join(' ', fields);
    }

    private static Dictionary<string, string?> Changed(ChangeRow row)
    {
        var fields = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (row.Changed is null)
            return fields;
        using var doc = JsonDocument.Parse(row.Changed);
        foreach (var f in doc.RootElement.EnumerateArray())
            fields[f.GetProperty("f").GetString()!] = f.GetProperty("old").ToString();
        return fields;
    }

    private static long TaskOf(ChangeRow row, JsonElement after)
    {
        if (Is(row.Entity, TaskEntity))
            return row.EntityId;
        return Is(row.Entity, NoteEntity)
            ? after.GetProperty(Camel(nameof(TaskNote.TaskId))).GetInt64()
            : after.GetProperty(Camel(nameof(Link.FromTaskId))).GetInt64();
    }

    private static bool Is(string? a, string? b)
    {
        return string.Equals(a, b, StringComparison.Ordinal);
    }

    private async Task<string> DisplayIdAsync(long taskId, Dictionary<long, string> cache, CancellationToken ct)
    {
        if (!cache.TryGetValue(taskId, out var id))
            cache[taskId] = id = (await _ubt.GetTaskAsync(TaskRef.Parse(TaskRefText(taskId)), ct).ConfigureAwait(false))
                .DisplayId;
        return id;
    }
}
