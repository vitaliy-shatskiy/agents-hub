using System.Text.Json;
using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Ubt;

/// <summary>Undo and redo of the site's writes: the stack, the preview and the apply in one write.</summary>
public sealed partial class UbtService
{
    /// <summary>The deepest the stack goes, and the most steps in one request.</summary>
    public const int MaxUndoSteps = 50;

    public static readonly TimeSpan UndoWindow = TimeSpan.FromHours(24);

    /// <summary>A property: the names are statics of other parts of this class.</summary>
    private static string[] UndoEntities => [TaskEntity, NoteEntity, TaskLabelEntity, LinkEntity];

    public Task<UndoPreview> UndoPreviewAsync(UndoDirection dir, int steps, CancellationToken ct)
    {
        Defined(dir);
        if (steps is < 1 or > MaxUndoSteps)
            throw new RefusedException($"steps {steps} is outside 1..{MaxUndoSteps}");
        return ReadAsync(async (db, c) =>
        {
            var stacks = await StacksAsync(db, _time.GetUtcNow(), c).ConfigureAwait(false);
            var order = dir == UndoDirection.Undo ? stacks.Undo : stacks.Redo;
            var plan = await PlanAsync(db, dir, [.. order.Take(steps)], stacks.UndoneBy, new HashSet<UndoFieldRef>(), c)
                .ConfigureAwait(false);
            var tasks = new HashSet<long>();
            var counted = new HashSet<long>();
            var shown = new List<PlannedStep>();
            var capped = false;
            foreach (var step in plan)
            {
                var reverts = Reverting(step).ToList();
                if (counted.Union(reverts).Count() > MaxBulk)
                {
                    capped = true;
                    break;
                }

                counted.UnionWith(reverts);
                tasks.UnionWith(step.TaskIds);
                shown.Add(step);
            }

            var views = (await ViewsAsync(db,
                        await db.Tasks.Where(t => tasks.Contains(t.Id)).ToListAsync(c).ConfigureAwait(false), c)
                    .ConfigureAwait(false))
                .ToDictionary(v => v.Id);
            return new UndoPreview([
                    .. shown.Select(s => new UndoStep(s.WriteId, s.At,
                    [
                        .. s.TaskIds.Order().Select(id => new UndoTaskAt(id, views[id].DisplayId, views[id].Revision))
                    ], [.. s.Changes.Select(x => x.Line)]))
                ],
                !capped && order.Count > shown.Count, capped);
        }, ct);
    }

    public Task<UndoResult> ApplyUndoAsync(UndoDirection dir, IReadOnlyList<UndoStepInput> steps, ChangeContext ctx,
        CancellationToken ct)
    {
        Defined(dir);
        ArgumentNullException.ThrowIfNull(ctx);
        if (ctx.Agent != OwnerAgent || ctx.Session is not { } session ||
            !session.StartsWith("site:", StringComparison.Ordinal))
            throw new RefusedException("only the owner undoes, from the site");
        if (steps is not { Count: > 0 } || steps.Count > MaxUndoSteps)
            throw new RefusedException($"1 to {MaxUndoSteps} steps at once");
        var pairs = steps.SelectMany(s => s.Tasks).ToList();
        return WriteScopedAsync(ctx, async (db, scope, c) =>
        {
            var stacks = await StacksAsync(db, scope.Now, c).ConfigureAwait(false);
            var order = dir == UndoDirection.Undo ? stacks.Undo : stacks.Redo;
            var writes = steps.Select(s => s.WriteId).ToList();
            if (!order.Take(writes.Count).SequenceEqual(writes))
                throw new UndoStackChangedException();
            var confirmed = steps.SelectMany(s => s.Confirmed).ToHashSet();
            // the plan runs again on the rows this write sees; the preview is never trusted
            var plan = await PlanAsync(db, dir, writes, stacks.UndoneBy, confirmed, c).ConfigureAwait(false);
            var touched = plan.SelectMany(Reverting).ToHashSet();
            if (touched.Count > MaxBulk)
                throw new RefusedException($"these steps touch {touched.Count} tasks: at most {MaxBulk} in one undo");
            // every task the plan reverts must be at the previewed revision; one the client left out counts as stale
            var seen = new Dictionary<long, long>();
            foreach (var pair in pairs)
                seen[(await FindAsync(db, pair.Ref, c).ConfigureAwait(false)).Id] = pair.Revision;
            var live = await db.Tasks.Where(t => touched.Contains(t.Id)).ToListAsync(c).ConfigureAwait(false);
            var stale = live.Where(t => !seen.TryGetValue(t.Id, out var r) || r != t.Revision).ToList();
            if (stale.Count > 0)
                throw new StaleTasksException([
                    .. (await ViewsAsync(db, stale, c).ConfigureAwait(false)).Select(v =>
                        new StaleTask(v.Id, v.DisplayId, v.Revision))
                ]);
            var (reverted, kept) = (0, 0);
            var done = new List<(long Write, List<UndoFieldRef> Fields)>();
            foreach (var step in plan)
            {
                var fields = new List<UndoFieldRef>();
                foreach (var change in step.Changes)
                {
                    var key = new UndoFieldRef(change.Row.Entity, change.Row.EntityId, change.Line.Field);
                    if (change.Line.Conflict && !(change.Line.Confirmable && confirmed.Contains(key)))
                    {
                        kept++;
                        continue;
                    }

                    await RevertAsync(db, dir, change, scope.Now, c).ConfigureAwait(false);
                    fields.Add(key);
                    reverted++;
                }

                done.Add((step.WriteId, fields));
            }

            var tasks = await db.Tasks.Where(t => touched.Contains(t.Id)).ToListAsync(c).ConfigureAwait(false);
            foreach (var task in tasks.Where(t => db.Entry(t).State == EntityState.Modified))
                task.UpdatedAt = scope.Now;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            // an apply that changed nothing logged no row: its write id belongs to the next write, so the ledger names none
            var logged = (await ChangeLogReader.ByWritesAsync(Connection(db), [scope.WriteId], c).ConfigureAwait(false))
                .Count > 0;
            foreach (var (write, fields) in done)
                db.Undos.Add(new UndoRecord
                {
                    Horizon = scope.WriteId - 1, UndoWriteId = logged ? scope.WriteId : null, TargetWriteId = write,
                    Kind = dir == UndoDirection.Undo ? UndoRecord.Undo : UndoRecord.Redo,
                    Fields = JsonSerializer.Serialize(fields, ChangeJson), At = scope.Now
                });
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return new UndoResult(await ViewsAsync(db, [.. tasks.OrderBy(t => t.Id)], c).ConfigureAwait(false),
                reverted, kept);
        }, ct);
    }

    /// <summary>None for a step refused whole.</summary>
    private static IEnumerable<long> Reverting(PlannedStep step)
    {
        return step.TaskIds.Count > MaxBulk ? [] : step.TaskIds;
    }

    /// <summary>The site writes of the window, minus undo and redo writes: undo = those not undone; redo = those undone since the newest ordinary write.</summary>
    private static async Task<UndoStacks> StacksAsync(UbtDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var candidates = await ChangeLogReader.SiteWritesAsync(Connection(db), UndoEntities, now - UndoWindow, ct)
            .ConfigureAwait(false);
        var ids = candidates.ToList();
        var records = await db.Undos.Where(u =>
                ids.Contains(u.TargetWriteId) || (u.UndoWriteId != null && ids.Contains(u.UndoWriteId.Value)))
            .OrderBy(u => u.Id).ToListAsync(ct).ConfigureAwait(false);
        var applies = records.Where(r => r.UndoWriteId is not null).Select(r => r.UndoWriteId!.Value).ToHashSet();
        var ordinary = candidates.Where(w => !applies.Contains(w)).ToList();
        var newest = records.GroupBy(r => r.TargetWriteId).ToDictionary(g => g.Key, g => g.Last());
        var undone = newest.Values.Where(r => r.Kind == UndoRecord.Undo).ToDictionary(r => r.TargetWriteId);
        var undo = ordinary.Where(w => !undone.ContainsKey(w)).Take(MaxUndoSteps).ToList();
        var top = ordinary.Count == 0 ? 0 : ordinary[0];
        var redo = undone.Values.Where(r => r.Horizon >= top && ordinary.Contains(r.TargetWriteId))
            .OrderByDescending(r => r.Id)
            .Select(r => r.TargetWriteId).Take(MaxUndoSteps).ToList();
        return new UndoStacks(undo, redo, undone);
    }

    /// <param name="Undo">Write ids, newest first.</param>
    /// <param name="Redo">Write ids, newest undo first.</param>
    /// <param name="UndoneBy">Each undone step's newest undo record.</param>
    private sealed record UndoStacks(
        IReadOnlyList<long> Undo,
        IReadOnlyList<long> Redo,
        IReadOnlyDictionary<long, UndoRecord> UndoneBy);
}