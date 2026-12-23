using System.Text.Json;
using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

namespace AgentsHub.Ubt;

/// <summary>One revert per change kind: logged values go back through the model's converters; the caller saves.</summary>
public sealed partial class UbtService
{
    private static async Task RevertAsync(UbtDbContext db, UndoDirection dir, PlannedChange change, DateTimeOffset now,
        CancellationToken ct)
    {
        var row = change.Row;
        var target = change.Target;
        switch (row.Entity, change.Line.Kind)
        {
            case (_, UndoChangeKind.Create):
                await RevertCreateAsync(db, row, IsTrue(target[CreateField]), now, ct).ConfigureAwait(false);
                break;
            case (_, UndoChangeKind.Status):
                var task = await db.Tasks.SingleAsync(t => t.Id == row.EntityId, ct).ConfigureAwait(false);
                var status = (ItemStatus)Model(db.Entry(task), StatusField, target[StatusField])!;
                await ApplyStatusAsync(db, task, status, null, null, now, ct).ConfigureAwait(false);
                foreach (var (field, value) in target.Where(x => x.Key != StatusField))
                    SetLogged(db.Entry(task), field, value);
                break;
            case (_, UndoChangeKind.Removal) when row.Entity == LinkEntity:
                var link = await db.Links.SingleAsync(l => l.Id == row.EntityId, ct).ConfigureAwait(false);
                await (IsTrue(target[RemovedField]) ? ApplyUnlinkAsync(db, link, ct) : RelinkAsync(db, link, ct))
                    .ConfigureAwait(false);
                break;
            default:
                SetLogged(await EntryAsync(db, row, ct).ConfigureAwait(false), change.Line.Field,
                    target[change.Line.Field]);
                break;
        }
    }

    /// <summary>Undoing a create hides it (a task is dropped); redo shows it again.</summary>
    private static async Task RevertCreateAsync(UbtDbContext db, ChangeRow row, bool show, DateTimeOffset now,
        CancellationToken ct)
    {
        if (row.Entity == TaskEntity)
        {
            var task = await db.Tasks.SingleAsync(t => t.Id == row.EntityId, ct).ConfigureAwait(false);
            var status = show
                ? (ItemStatus)Model(db.Entry(task), StatusField, Values(row.After)[StatusField])!
                : ItemStatus.Dropped;
            await ApplyStatusAsync(db, task, status, show ? null : "undone", null, now, ct).ConfigureAwait(false);
        }
        else if (row.Entity == NoteEntity)
        {
            (await db.Notes.SingleAsync(n => n.Id == row.EntityId, ct).ConfigureAwait(false)).HiddenByUndo = !show;
        }
        else if (row.Entity == LinkEntity)
        {
            var link = await db.Links.SingleAsync(l => l.Id == row.EntityId, ct).ConfigureAwait(false);
            link.HiddenByUndo = !show;
            await (show ? RelinkAsync(db, link, ct) : ApplyUnlinkAsync(db, link, ct)).ConfigureAwait(false);
        }
        else if (row.Entity == TaskLabelEntity)
        {
            (await db.TaskLabels.SingleAsync(x => x.Id == row.EntityId, ct).ConfigureAwait(false)).IsRemoved = !show;
        }
    }

    /// <summary>The plan has already checked for a live twin and a cycle.</summary>
    private static async Task RelinkAsync(UbtDbContext db, Link link, CancellationToken ct)
    {
        if (!link.IsRemoved)
            return;
        link.IsRemoved = false;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        if (LinkTypes.AffectsReadiness(link.Type))
        {
            await RecomputeAsync(db, [link.FromTaskId, link.ToTaskId],
                await ReadinessEdgesAsync(db, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task<EntityEntry> EntryAsync(UbtDbContext db, ChangeRow row, CancellationToken ct)
    {
        object entity = row.Entity == TaskEntity
            ? await db.Tasks.SingleAsync(t => t.Id == row.EntityId, ct).ConfigureAwait(false)
            : row.Entity == NoteEntity
                ? await db.Notes.SingleAsync(n => n.Id == row.EntityId, ct).ConfigureAwait(false)
                : row.Entity == LinkEntity
                    ? await db.Links.SingleAsync(l => l.Id == row.EntityId, ct).ConfigureAwait(false)
                    : await db.TaskLabels.SingleAsync(x => x.Id == row.EntityId, ct).ConfigureAwait(false);
        return db.Entry(entity);
    }

    /// <summary>Sets the property a log field names (camelCase) to the logged value.</summary>
    private static void SetLogged(EntityEntry entry, string field, JsonElement value)
    {
        entry.Property(PropertyOf(entry, field).Name).CurrentValue = Model(entry, field, value);
    }

    private static object? Model(EntityEntry entry, string field, JsonElement value)
    {
        return ChangeLogReader.ModelValue(PropertyOf(entry, field), value);
    }

    private static IProperty PropertyOf(EntityEntry entry, string field)
    {
        return entry.Metadata.GetProperties().Single(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name) == field);
    }
}