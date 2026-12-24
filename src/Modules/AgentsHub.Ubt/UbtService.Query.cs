using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Persistence;
using AgentsHub.Ubt.Readiness;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Ubt;

public sealed partial class UbtService
{
    private const string BlockedWord = "blocked";

    private static readonly string[] DisplayStatuses =
        ["open", "in_progress", BlockedWord, "waiting", "deferred", "watch", "done", "dropped"];

    public Task<TaskSlice> QueryTasksAsync(TaskFilter f, TaskOrder order, TaskKey? after, int limit,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (limit is < 1 or > MaxLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxLimit}");
        Defined(order);
        Validate(f);
        var now = _time.GetUtcNow();
        return ReadAsync(async (db, c) =>
        {
            var filtered = await FilteredAsync(db, f, now, c).ConfigureAwait(false);
            var total = await filtered.CountAsync(c).ConfigureAwait(false);
            var rows = filtered.Join(db.Projects, t => t.ProjectId, p => p.Id,
                (t, p) => new KeyedTask { T = t, Key = p.Key });
            if (after is not null)
                rows = After(rows, order, after);
            var page = await Ordered(rows, order).Select(x => x.T).Take(limit + 1).ToListAsync(c).ConfigureAwait(false);
            var tasks = await ViewsAsync(db, [.. page.Take(limit)], c).ConfigureAwait(false);
            return new TaskSlice(tasks, total, page.Count > limit);
        }, ct);
    }

    public Task<TaskCounts> CountTasksAsync(TaskFilter f, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(f);
        Validate(f);
        var now = _time.GetUtcNow();
        return ReadAsync(async (db, c) =>
        {
            var filtered = await FilteredAsync(db, f, now, c).ConfigureAwait(false);
            // one grouped statement: the display status and the board column both follow from (status, blocked)
            var groups = await filtered
                .GroupBy(t => new
                {
                    t.Status,
                    Blocked = t.IsBlocked && (t.Status == ItemStatus.Open || t.Status == ItemStatus.InProgress)
                })
                .Select(g => new { g.Key.Status, g.Key.Blocked, Count = g.Count() })
                .ToListAsync(c).ConfigureAwait(false);
            var byStatus = DisplayStatuses.ToDictionary(s => s, _ => 0, StringComparer.Ordinal);
            var byColumn = DisplayStatuses.ToDictionary(s => s, _ => 0, StringComparer.Ordinal);
            foreach (var g in groups)
            {
                var text = ItemStatusConverter.ToText(g.Status);
                byStatus[g.Blocked ? BlockedWord : text] += g.Count;
                byColumn[g.Blocked && g.Status == ItemStatus.Open ? BlockedWord : text] += g.Count;
            }

            return new TaskCounts(groups.Sum(g => g.Count), byStatus, byColumn);
        }, ct);
    }

    public Task<IReadOnlyList<TaskView>> GetTasksAsync(IReadOnlyList<long> ids, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return ReadAsync<IReadOnlyList<TaskView>>(async (db, c) =>
        {
            if (ids.Count == 0)
                return [];
            var distinct = ids.Distinct().ToList();
            var tasks = await db.Tasks.Where(t => distinct.Contains(t.Id)).ToListAsync(c).ConfigureAwait(false);
            var views = (await ViewsAsync(db, tasks, c).ConfigureAwait(false)).ToDictionary(v => v.Id);
            return [.. ids.Where(views.ContainsKey).Select(id => views[id])];
        }, ct);
    }

    public Task<IReadOnlyDictionary<long, IReadOnlyList<string>>> ExplainBlockedManyAsync(IReadOnlyList<long> ids,
        IReadOnlyCollection<long>? visibleOrgs, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return ReadAsync<IReadOnlyDictionary<long, IReadOnlyList<string>>>(async (db, c) =>
        {
            var distinct = ids.Distinct().ToList();
            var tasks = await db.Tasks.Where(t => distinct.Contains(t.Id)).Select(t => new { t.Id, t.Status })
                .ToDictionaryAsync(t => t.Id, t => t.Status, c).ConfigureAwait(false);
            var result = new Dictionary<long, IReadOnlyList<string>>();
            var open = tasks.Where(t => !IsClosed(t.Value)).Select(t => t.Key).ToList();
            foreach (var id in tasks.Keys.Except(open))
                result[id] = [];
            if (open.Count == 0)
                return result;
            var edges = await ReadinessEdgesAsync(db, c).ConfigureAwait(false);
            var inputs = open.ToDictionary(id => id, id => InputsFor([id], edges));
            var all = inputs.Values.SelectMany(x => x).Distinct().ToList();
            var rows = await db.Tasks.Where(t => all.Contains(t.Id))
                .Join(db.Projects, t => t.ProjectId, p => p.Id,
                    (t, p) => new { t.Id, t.Status, p.Key, t.Number, t.OrgId })
                .ToDictionaryAsync(x => x.Id, c).ConfigureAwait(false);
            // each task over its own inputs, exactly as ExplainBlockedAsync reads them
            foreach (var id in open)
                result[id] = ReadinessCalculator.Explain(id, inputs[id].ToDictionary(x => x, x => rows[x].Status),
                    edges,
                    x => DisplayId(rows[x].Key, rows[x].Number), x => IsVisible(rows[x].OrgId, visibleOrgs));
            return result;
        }, ct);
    }

    private static void Validate(TaskFilter f)
    {
        Defined(f.Org);
        foreach (var s in f.Statuses ?? [])
            if (!DisplayStatuses.Contains(s, StringComparer.Ordinal))
                throw new RefusedException($"status '{s}' is not one of {string.Join(", ", DisplayStatuses)}");
        foreach (var p in f.Priorities ?? [])
            Defined(p);
        foreach (var s in f.Sizes ?? [])
            Defined(s);
        foreach (var l in f.Labels ?? [])
            ValidLabel(l);
        if (f.ChangedBy is { } by)
            Defined(by);
    }

    private static async Task<IQueryable<TaskItem>> FilteredAsync(UbtDbContext db, TaskFilter f, DateTimeOffset now,
        CancellationToken ct)
    {
        IQueryable<TaskItem> tasks = db.Tasks;
        if (f.ProjectKeys is { Count: > 0 } keys)
        {
            var k = keys.ToList();
            tasks = tasks.Where(t => db.Projects.Any(p => p.Id == t.ProjectId && k.Contains(p.Key)));
        }

        if (f.Org != DataScope.All)
        {
            var cls = f.Org == DataScope.Work ? DataClass.Work : DataClass.Personal;
            tasks = tasks.Where(t => db.Orgs.Any(o => o.Id == t.OrgId && o.DataClass == cls));
        }

        // a task id or bare number naming a task in scope returns that task alone, whatever the other conditions; an unknown id is a word search
        if (f.Text is { Length: > 0 } idText && TextId().Match(idText) is { Success: true } m)
        {
            var byId = ById(db, tasks, m);
            if (await byId.AnyAsync(ct).ConfigureAwait(false))
                return OnlyIds(byId, f);
        }

        if (f.Statuses is { Count: > 0 } statuses)
        {
            var plain = statuses.Where(s => s is not ("open" or "in_progress" or BlockedWord))
                .Select(ItemStatusConverter.FromText).ToList();
            var open = statuses.Contains("open");
            var inProgress = statuses.Contains("in_progress");
            var blocked = statuses.Contains(BlockedWord);
            tasks = tasks.Where(t => plain.Contains(t.Status)
                                     || (open && t.Status == ItemStatus.Open && !t.IsBlocked)
                                     || (inProgress && t.Status == ItemStatus.InProgress && !t.IsBlocked)
                                     || (blocked && t.IsBlocked &&
                                         (t.Status == ItemStatus.Open || t.Status == ItemStatus.InProgress)));
        }

        if (f.Types is { Count: > 0 } types)
        {
            var ty = types.ToList();
            tasks = tasks.Where(t => ty.Contains(t.Type));
        }

        if (f.Priorities is { Count: > 0 } priorities)
        {
            var pr = priorities.ToList();
            tasks = tasks.Where(t => pr.Contains(t.Priority));
        }

        if (f.Sizes is { Count: > 0 } sizes)
        {
            var sz = sizes.Select(s => (TaskSize?)s).ToList();
            tasks = tasks.Where(t => sz.Contains(t.Size));
        }

        foreach (var label in (f.Labels ?? []).Distinct(StringComparer.Ordinal))
            tasks = tasks.Where(t => db.TaskLabels.Any(x =>
                x.TaskId == t.Id && !x.IsRemoved && db.Labels.Any(l => l.Id == x.LabelId && l.Name == label)));
        if (f.ReadyOnly)
            tasks = tasks.Where(t => t.Status == ItemStatus.Open && !t.IsBlocked)
                .Where(t => t.DeferUntil == null || t.DeferUntil <= now)
                .Where(t => !db.TaskLabels.Any(x =>
                    x.TaskId == t.Id && !x.IsRemoved &&
                    db.Labels.Any(l => l.Id == x.LabelId && l.Name == NeedsOwnerLabel)));
        if (f.BlockedOnly)
            tasks = tasks.Where(t => t.IsBlocked && (t.Status == ItemStatus.Open || t.Status == ItemStatus.InProgress));
        if (f.ChangedSince is { } since)
            tasks = tasks.Where(t => t.UpdatedAt >= since);
        if (f.ChangedBy is not null || f.ChangedBySession is not null)
        {
            // a readiness-only row counts as the latest row here: a known imprecision of the filter
            var latest = (await ChangeLogReader.LatestPerEntityAsync(Connection(db), TaskEntity,
                f.ChangedBy is null ? null : OwnerAgent,
                f.ChangedBy == AuthorKind.Agent, f.ChangedBySession, ct).ConfigureAwait(false)).ToList();
            tasks = tasks.Where(t => latest.Contains(t.Id));
        }

        if (f.Text is { Length: > 0 } text)
        {
            var pattern = $"%{LikeEscape().Replace(text, @"\$0")}%";
            tasks = tasks.Where(t => EF.Functions.Like(t.Title, pattern, @"\")
                                     || (t.Description != null && EF.Functions.Like(t.Description, pattern, @"\")));
        }

        return OnlyIds(tasks, f);
    }

    /// <summary>The hub's own id restriction, applied last on every path.</summary>
    private static IQueryable<TaskItem> OnlyIds(IQueryable<TaskItem> tasks, TaskFilter f)
    {
        if (f.Ids is not { } ids)
            return tasks;
        var only = ids.ToList();
        return tasks.Where(t => only.Contains(t.Id));
    }

    [GeneratedRegex(@"^\s*(?:([A-Za-z][A-Za-z0-9]{1,9})-)?([0-9]{1,18})\s*\z")]
    private static partial Regex TextId();

    private static IQueryable<TaskItem> ById(UbtDbContext db, IQueryable<TaskItem> tasks, Match m)
    {
        var number = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        if (!m.Groups[1].Success)
            return tasks.Where(t => t.Number == number);
        // keys are stored upper case (TaskRef.Parse)
        var key = m.Groups[1].Value.ToUpperInvariant();
        return tasks.Where(t => t.Number == number && db.Projects.Any(p => p.Id == t.ProjectId && p.Key == key));
    }

    private static IQueryable<KeyedTask> Ordered(IQueryable<KeyedTask> rows, TaskOrder order)
    {
        return order switch
        {
            TaskOrder.Number => rows.OrderBy(x => x.Key).ThenBy(x => x.T.Number).ThenBy(x => x.T.Id),
            TaskOrder.UpdatedDesc => rows.OrderByDescending(x => x.T.UpdatedAt).ThenByDescending(x => x.T.Id),
            // the stored names P0..P4 sort as the priorities do
            TaskOrder.Priority => rows.OrderBy(x => x.T.Priority).ThenByDescending(x => x.T.UpdatedAt)
                .ThenByDescending(x => x.T.Id),
            TaskOrder.Newest => rows.OrderByDescending(x => x.T.CreatedAt).ThenByDescending(x => x.T.Id),
            _ => throw new RefusedException($"{order} is not a TaskOrder")
        };
    }

    /// <summary>The rows strictly after <paramref name="k"/>; the order ends in the unique id, so equal keys never skip or repeat a row.</summary>
    [SuppressMessage("Globalization", "CA1309",
        Justification =
            "an expression tree EF turns into SQL: the column's BINARY collation compares ordinally; the StringComparison overload has no translation")]
    private static IQueryable<KeyedTask> After(IQueryable<KeyedTask> rows, TaskOrder order, TaskKey k)
    {
        var key = k.ProjectKey;
        var (number, updated, created, id) = (k.Number, k.UpdatedAt, k.CreatedAt, k.Id);
        // an enum stored as text compares only through equality and IN
        var lower = Enum.GetValues<Priority>().Where(p => p > k.Priority).ToList();
        var priority = k.Priority;
        return order switch
        {
            TaskOrder.Number => rows.Where(x => string.Compare(x.Key, key) > 0
                                                || (x.Key == key && (x.T.Number > number ||
                                                                     (x.T.Number == number && x.T.Id > id)))),
            TaskOrder.UpdatedDesc => rows.Where(x =>
                x.T.UpdatedAt < updated || (x.T.UpdatedAt == updated && x.T.Id < id)),
            TaskOrder.Priority => rows.Where(x => lower.Contains(x.T.Priority)
                                                  || (x.T.Priority == priority && (x.T.UpdatedAt < updated ||
                                                      (x.T.UpdatedAt == updated && x.T.Id < id)))),
            TaskOrder.Newest => rows.Where(x => x.T.CreatedAt < created || (x.T.CreatedAt == created && x.T.Id < id)),
            _ => throw new RefusedException($"{order} is not a TaskOrder")
        };
    }

    private sealed class KeyedTask
    {
        public required TaskItem T { get; init; }
        public required string Key { get; init; }
    }
}