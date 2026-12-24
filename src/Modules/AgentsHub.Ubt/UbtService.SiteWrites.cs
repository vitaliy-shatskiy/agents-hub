using System.Globalization;
using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Ubt;

public enum AnswerOutcome
{
    Open,
    Done,
    Drop
}

/// <param name="Since">When <c>needs-owner</c> was last added, by <paramref name="AskedBy"/>.</param>
/// <param name="Question">The description's first paragraph, else the newest note.</param>
/// <param name="ContextNote">The newest note when it is not the question.</param>
public sealed record WaitingItem(
    TaskView Task,
    DateTimeOffset Since,
    Provenance AskedBy,
    string? Question,
    string? ContextNote);

public sealed record WaitingKey(Priority Priority, DateTimeOffset Since, long Id);

public sealed record WaitingPage(IReadOnlyList<WaitingItem> Items, int Total, bool HasMore);

/// <summary>The site's writes: each checks the revision the user saw inside its transaction (D104).</summary>
public sealed partial class UbtService
{
    /// <summary>The one bulk cap, read by the API and the UI.</summary>
    public const int MaxBulk = 100;

    private const int MaxWaitingLimit = 50;
    private const int ColourSlots = 8;
    private const string DuplicatesLink = "duplicates";

    public Task<TaskView> DeferAsync(TaskRef r, DateTimeOffset until, long expectedRevision, ChangeContext ctx,
        CancellationToken ct)
    {
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var task = await FindAsync(db, r, c).ConfigureAwait(false);
            CheckRevision(task, expectedRevision);
            await ApplyStatusAsync(db, task, ItemStatus.Deferred, null, null, now, c).ConfigureAwait(false);
            task.DeferUntil = until;
            return await SaveAsync(db, task, now, c).ConfigureAwait(false);
        }, ct);
    }

    public Task<TaskView> CloseAsDuplicateAsync(TaskRef duplicate, TaskRef original, long expectedRevision,
        ChangeContext ctx, CancellationToken ct)
    {
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var dup = await FindAsync(db, duplicate, c).ConfigureAwait(false);
            var orig = await FindAsync(db, original, c).ConfigureAwait(false);
            if (dup.Id == orig.Id)
                throw new RefusedException($"{duplicate.Text} cannot duplicate itself");
            CheckRevision(dup, expectedRevision);
            if (IsClosed(dup.Status))
                throw new RefusedException($"{duplicate.Text} is {ItemStatusConverter.ToText(dup.Status)}");
            var origId = (await ViewAsync(db, orig, c).ConfigureAwait(false)).DisplayId;
            await ApplyStatusAsync(db, dup, ItemStatus.Dropped, $"duplicate of {origId}", null, now, c)
                .ConfigureAwait(false);
            // the link's save below writes the status too: stamp it now, as SaveAsync would
            dup.UpdatedAt = now;
            await ApplyLinkAsync(db, dup, orig, DuplicatesLink, c).ConfigureAwait(false);
            return await SaveAsync(db, dup, now, c).ConfigureAwait(false);
        }, ct);
    }

    public Task<TaskView> AnswerAsync(TaskRef r, string note, AnswerOutcome outcome, long expectedRevision,
        ChangeContext ctx, CancellationToken ct)
    {
        Required(note, "note");
        Defined(outcome);
        var status = outcome switch
        {
            AnswerOutcome.Done => ItemStatus.Done,
            AnswerOutcome.Drop => ItemStatus.Dropped,
            _ => ItemStatus.Open
        };
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var task = await FindAsync(db, r, c).ConfigureAwait(false);
            CheckRevision(task, expectedRevision);
            if (!await HasLabelAsync(db, task.Id, NeedsOwnerLabel, c).ConfigureAwait(false))
                throw new RefusedException($"{r.Text} is not waiting for the owner");
            await ApplyLabelAsync(db, task, NeedsOwnerLabel, false, c).ConfigureAwait(false);
            await ApplyStatusAsync(db, task, status, null, note, now, c).ConfigureAwait(false);
            return await SaveAsync(db, task, now, c).ConfigureAwait(false);
        }, ct);
    }

    public Task<TaskView> SetLabelAtAsync(TaskRef r, string label, bool present, long expectedRevision,
        ChangeContext ctx, CancellationToken ct)
    {
        ValidLabel(label);
        return AtAsync(r, expectedRevision, ctx, (db, task, _, c) => ApplyLabelAsync(db, task, label, present, c), ct);
    }

    public Task<TaskView> AddNoteAtAsync(TaskRef r, string text, long expectedRevision, ChangeContext ctx,
        CancellationToken ct)
    {
        Required(text, "note");
        return AtAsync(r, expectedRevision, ctx, (db, task, now, _) =>
        {
            AddNote(db, task, text, now);
            return Task.CompletedTask;
        }, ct);
    }

    public Task<TaskView> AddLinkAtAsync(TaskRef task, TaskRef other, string type, bool outgoing, long expectedRevision,
        ChangeContext ctx, CancellationToken ct)
    {
        if (!LinkTypes.IsValid(type))
            throw new RefusedException($"link type '{type}' must be lower-kebab, 2-40 characters");
        return AtAsync(task, expectedRevision, ctx, async (db, t, _, c) =>
        {
            var o = await FindAsync(db, other, c).ConfigureAwait(false);
            if (t.Id == o.Id)
                throw new RefusedException($"{task.Text} cannot link to itself");
            await (outgoing ? ApplyLinkAsync(db, t, o, type, c) : ApplyLinkAsync(db, o, t, type, c))
                .ConfigureAwait(false);
        }, ct);
    }

    public Task<TaskView> RemoveLinkAtAsync(TaskRef task, long linkId, long expectedRevision, ChangeContext ctx,
        CancellationToken ct)
    {
        return AtAsync(task, expectedRevision, ctx, async (db, t, _, c) =>
        {
            var link = await db.Links
                           .SingleOrDefaultAsync(l => l.Id == linkId && (l.FromTaskId == t.Id || l.ToTaskId == t.Id), c)
                           .ConfigureAwait(false)
                       ?? throw NotFoundException.Of($"link #{linkId} of {task.Text}");
            await ApplyUnlinkAsync(db, link, c).ConfigureAwait(false);
        }, ct);
    }

    /// <remarks>The <c>owner</c> may release any claim: the revision check is the guard.</remarks>
    public Task<TaskView> ReleaseAtAsync(TaskRef r, long expectedRevision, ChangeContext ctx, CancellationToken ct)
    {
        return AtAsync(r, expectedRevision, ctx, (_, task, _, _) =>
        {
            ApplyRelease(task, r, ctx.Session ?? ctx.Agent, true);
            return Task.CompletedTask;
        }, ct);
    }

    public Task<IReadOnlyList<TaskView>> SetStatusManyAtAsync(IReadOnlyList<TaskAt> tasks, ItemStatus s, string? reason,
        ChangeContext ctx,
        CancellationToken ct)
    {
        Defined(s);
        return ManyAtAsync(tasks, ctx, (db, task, now, c) => ApplyStatusAsync(db, task, s, reason, null, now, c), ct);
    }

    public Task<IReadOnlyList<TaskView>> SetPriorityManyAtAsync(IReadOnlyList<TaskAt> tasks, Priority p,
        ChangeContext ctx, CancellationToken ct)
    {
        Defined(p);
        return ManyAtAsync(tasks, ctx, (_, task, _, _) =>
        {
            task.Priority = p;
            return Task.CompletedTask;
        }, ct);
    }

    public Task<IReadOnlyList<TaskView>> SetLabelManyAtAsync(IReadOnlyList<TaskAt> tasks, string label, bool present,
        ChangeContext ctx, CancellationToken ct)
    {
        ValidLabel(label);
        return ManyAtAsync(tasks, ctx, (db, task, _, c) => ApplyLabelAsync(db, task, label, present, c), ct);
    }

    public Task<WaitingPage> WaitingAsync(TaskFilter scope, WaitingKey? after, int limit, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (limit is < 1 or > MaxWaitingLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxWaitingLimit}");
        Validate(scope);
        var now = _time.GetUtcNow();
        return ReadAsync(async (db, c) =>
        {
            var filtered =
                await FilteredAsync(db, scope with { Labels = [.. scope.Labels ?? [], NeedsOwnerLabel] }, now, c)
                    .ConfigureAwait(false);
            // the waiting set is small (open questions), so it is ordered here by the log's Since
            var tasks = await filtered.Where(t => t.Status != ItemStatus.Done && t.Status != ItemStatus.Dropped)
                .ToListAsync(c).ConfigureAwait(false);
            var ids = tasks.Select(t => t.Id).ToList();
            var labelRows = await db.TaskLabels.Where(x => ids.Contains(x.TaskId) && !x.IsRemoved)
                .Join(db.Labels.Where(l => l.Name == NeedsOwnerLabel), x => x.LabelId, l => l.Id,
                    (x, _) => new { x.Id, x.TaskId })
                .ToListAsync(c).ConfigureAwait(false);
            // each add of a label is a new task-label row, so the live row's create row is the last add
            var adds = (await ChangeLogReader
                    .CreatesAsync(Connection(db), TaskLabelEntity, [.. labelRows.Select(x => x.Id)], c)
                    .ConfigureAwait(false))
                .ToDictionary(x => x.EntityId);
            // a label row without its create row in the log (written outside the writer): its own newest row, else the task's last change
            var missing = labelRows.Where(x => !adds.ContainsKey(x.Id)).Select(x => x.Id).ToList();
            var own = missing.Count == 0
                ? new Dictionary<long, ChangeRow>()
                : (await ChangeLogReader
                    .RowsForAsync(Connection(db), [(TaskLabelEntity, missing)], null, int.MaxValue, c)
                    .ConfigureAwait(false)).GroupBy(x => x.EntityId).ToDictionary(g => g.Key, g => g.First());
            var addOf = labelRows.ToDictionary(x => x.TaskId,
                x => adds.GetValueOrDefault(x.Id) ?? own.GetValueOrDefault(x.Id));
            var ordered = tasks.Select(t => (Task: t, Add: addOf[t.Id] ?? Unlogged(t)))
                .OrderBy(x => x.Task.Priority).ThenBy(x => x.Add.At).ThenBy(x => x.Task.Id).ToList();
            var rest = after is null
                ? ordered
                : [.. ordered.SkipWhile(x => !IsAfter(x.Task.Priority, x.Add.At, x.Task.Id, after))];
            var page = rest.Take(limit).ToList();
            var pageIds = page.Select(x => x.Task.Id).ToList();
            var notes = (await db.Notes.Where(n => pageIds.Contains(n.TaskId) && !n.HiddenByUndo).ToListAsync(c)
                    .ConfigureAwait(false))
                .GroupBy(n => n.TaskId).ToDictionary(g => g.Key, g => g.MaxBy(n => n.Id)!.Text);
            var views = await ViewsAsync(db, [.. page.Select(x => x.Task)], c).ConfigureAwait(false);
            var items = page.Select((x, i) =>
            {
                var newest = notes.GetValueOrDefault(x.Task.Id);
                var paragraph = FirstParagraph(x.Task.Description);
                return new WaitingItem(views[i], x.Add.At,
                    new Provenance(x.Add.At, x.Add.Agent, x.Add.Session, x.Add.Account, x.Add.Model, x.Add.Tokens),
                    paragraph ?? newest, paragraph is null ? null : newest);
            }).ToList();
            return new WaitingPage(items, ordered.Count, rest.Count > limit);
        }, ct);
    }

    public async Task<ProjectView> ConfirmProjectAsync(string projectKey, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (!string.Equals(ctx.Agent, OwnerAgent, StringComparison.Ordinal))
            throw new RefusedException("only the owner confirms a project");
        var id = await WriteAsync(ctx, async (db, _, c) =>
        {
            var project = await db.Projects.SingleOrDefaultAsync(p => p.Key == projectKey, c).ConfigureAwait(false)
                          ?? throw NotFoundException.Of($"project {projectKey}");
            if (!project.Confirmed)
            {
                project.Confirmed = true;
                await db.SaveChangesAsync(c).ConfigureAwait(false);
            }

            return project.Id;
        }, ct).ConfigureAwait(false);
        // a project that already has a colour slot keeps it
        await WriteAsync(ChangeContext.Hub, async (db, _, c) =>
        {
            var projects = await db.Projects.OrderBy(p => p.Id).ToListAsync(c).ConfigureAwait(false);
            var project = projects.Single(p => p.Id == id);
            if (SlotOf(project.Colour) is not null)
                return 0;
            project.Colour = SlotText(NextSlot(projects.Select(p => p.Colour)));
            return await db.SaveChangesAsync(c).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
        return (await ProjectsAsync(ct).ConfigureAwait(false)).Single(p => p.Id == id);
    }

    public Task<int> EnsureColourSlotsAsync(ChangeContext ctx, CancellationToken ct)
    {
        return WriteAsync(ctx, async (db, _, c) =>
        {
            var projects = await db.Projects.OrderBy(p => p.Id).ToListAsync(c).ConfigureAwait(false);
            var given = 0;
            foreach (var p in projects.Where(p => p.Confirmed && SlotOf(p.Colour) is null))
            {
                p.Colour = SlotText(NextSlot(projects.Select(x => x.Colour)));
                given++;
            }

            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return given;
        }, ct);
    }

    private Task<TaskView> AtAsync(TaskRef r, long expectedRevision, ChangeContext ctx,
        Func<UbtDbContext, TaskItem, DateTimeOffset, CancellationToken, Task> change,
        CancellationToken ct)
    {
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var task = await FindAsync(db, r, c).ConfigureAwait(false);
            CheckRevision(task, expectedRevision);
            await change(db, task, now, c).ConfigureAwait(false);
            return await SaveAsync(db, task, now, c).ConfigureAwait(false);
        }, ct);
    }

    /// <summary>
    ///     A bulk write in one transaction: every task is read and every revision checked before any change, so an unknown
    ///     reference
    ///     (<see cref="NotFoundException" />) or any stale pair (<see cref="StaleTasksException" /> naming all of them) writes
    ///     nothing.
    /// </summary>
    private Task<IReadOnlyList<TaskView>> ManyAtAsync(IReadOnlyList<TaskAt> pairs, ChangeContext ctx,
        Func<UbtDbContext, TaskItem, DateTimeOffset, CancellationToken, Task> change, CancellationToken ct)
    {
        if (pairs is not { Count: > 0 })
            throw new RefusedException("no task to change");
        if (pairs.Count > MaxBulk)
            throw new RefusedException($"at most {MaxBulk} tasks at once");
        return WriteAsync<IReadOnlyList<TaskView>>(ctx, async (db, now, c) =>
        {
            var read = new List<(TaskItem Task, long Expected)>();
            foreach (var pair in pairs)
                read.Add((await FindAsync(db, pair.Ref, c).ConfigureAwait(false), pair.Revision));
            var stale = read.Where(x => x.Task.Revision != x.Expected).Select(x => x.Task).DistinctBy(t => t.Id)
                .ToList();
            if (stale.Count > 0)
                throw new StaleTasksException([
                    .. (await ViewsAsync(db, stale, c).ConfigureAwait(false)).Select(v =>
                        new StaleTask(v.Id, v.DisplayId, v.Revision))
                ]);
            var tasks = read.Select(x => x.Task).DistinctBy(t => t.Id).ToList();
            foreach (var task in tasks)
                await change(db, task, now, c).ConfigureAwait(false);
            foreach (var task in tasks.Where(t => db.Entry(t).State == EntityState.Modified))
                task.UpdatedAt = now;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return await ViewsAsync(db, tasks, c).ConfigureAwait(false);
        }, ct);
    }

    private static ChangeRow Unlogged(TaskItem t)
    {
        return new ChangeRow(0, t.UpdatedAt, TaskLabelEntity, 0, "create", "{}", null, null, null, null, null, null,
            t.OrgId,
            t.ProjectId);
    }

    private static Task<bool> HasLabelAsync(UbtDbContext db, long taskId, string label, CancellationToken ct)
    {
        return db.TaskLabels.AnyAsync(
            x => x.TaskId == taskId && !x.IsRemoved && db.Labels.Any(l => l.Id == x.LabelId && l.Name == label), ct);
    }

    private static bool IsAfter(Priority priority, DateTimeOffset since, long id, WaitingKey k)
    {
        return priority > k.Priority ||
               (priority == k.Priority && (since > k.Since || (since == k.Since && id > k.Id)));
    }

    private static string? FirstParagraph(string? text)
    {
        return text?.Replace("\r\n", "\n", StringComparison.Ordinal).Split("\n\n").Select(p => p.Trim())
            .FirstOrDefault(p => p.Length > 0);
    }

    private static bool IsSet(TaskPatch p, TaskField f)
    {
        return f switch
        {
            TaskField.Size => p.Size is not null,
            TaskField.Hours => p.Hours is not null,
            TaskField.Description => p.Description is not null,
            TaskField.Design => p.Design is not null,
            TaskField.Acceptance => p.Acceptance is not null,
            TaskField.DeferUntil => p.DeferUntil is not null,
            TaskField.DueAt => p.DueAt is not null,
            _ => false
        };
    }

    private static void Clear(TaskItem t, TaskField f)
    {
        switch (f)
        {
            case TaskField.Size: t.Size = null; break;
            case TaskField.Hours: t.Hours = null; break;
            case TaskField.Description: t.Description = null; break;
            case TaskField.Design: t.Design = null; break;
            case TaskField.Acceptance: t.Acceptance = null; break;
            case TaskField.DeferUntil: t.DeferUntil = null; break;
            case TaskField.DueAt: t.DueAt = null; break;
            default: throw new RefusedException($"{f} is not a TaskField");
        }
    }

    /// <summary>A stored colour slot, "1" to "8"; anything else is none.</summary>
    private static int? SlotOf(string? colour)
    {
        return int.TryParse(colour, NumberStyles.None, CultureInfo.InvariantCulture, out var n) &&
               n is >= 1 and <= ColourSlots
            ? n
            : null;
    }

    /// <summary>The slot after the highest given one; the ninth and later share the last.</summary>
    private static int NextSlot(IEnumerable<string?> colours)
    {
        return Math.Min(ColourSlots, colours.Select(c => SlotOf(c) ?? 0).DefaultIfEmpty(0).Max() + 1);
    }

    private static string SlotText(int slot)
    {
        return slot.ToString(CultureInfo.InvariantCulture);
    }
}