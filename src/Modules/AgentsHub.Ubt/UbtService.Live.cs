using System.Text.Json;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Ubt;

public sealed partial class UbtService
{
    private const int MaxActivityLimit = 100;

    private const int ChangedChunk = 500;

    /// <summary>A row changing only these fields is not "a change by".</summary>
    private static readonly HashSet<string> RecomputeFields = new(["isBlocked", "updatedAt"], StringComparer.Ordinal);

    public Task<IReadOnlyDictionary<long, TaskProvenance>> ProvenanceAsync(IReadOnlyList<long> taskIds,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taskIds);
        return ReadAsync<IReadOnlyDictionary<long, TaskProvenance>>(async (db, c) =>
        {
            var asked = taskIds.Distinct().ToList();
            var ids = await db.Tasks.Where(t => asked.Contains(t.Id)).Select(t => t.Id).ToListAsync(c)
                .ConfigureAwait(false);
            var result = new Dictionary<long, TaskProvenance>();
            if (ids.Count == 0)
                return result;
            var notes = await db.Notes.Where(n => ids.Contains(n.TaskId)).Select(n => new { n.Id, n.TaskId })
                .ToListAsync(c).ConfigureAwait(false);
            var labels = await db.TaskLabels.Where(x => ids.Contains(x.TaskId)).Select(x => new { x.Id, x.TaskId })
                .ToListAsync(c).ConfigureAwait(false);
            var links = await db.Links.Where(l => ids.Contains(l.FromTaskId) || ids.Contains(l.ToTaskId))
                .Select(l => new { l.Id, l.FromTaskId, l.ToTaskId }).ToListAsync(c).ConfigureAwait(false);
            IReadOnlyList<(string, IReadOnlyCollection<long>)> sets =
            [
                (TaskEntity, ids), (NoteEntity, [.. notes.Select(n => n.Id)]),
                (TaskLabelEntity, [.. labels.Select(x => x.Id)]),
                (LinkEntity, [.. links.Select(l => l.Id)])
            ];
            var rows = await ChangeLogReader.RowsForAsync(Connection(db), sets, null, int.MaxValue, c)
                .ConfigureAwait(false);
            var noteTask = notes.ToDictionary(n => n.Id, n => n.TaskId);
            var labelTask = labels.ToDictionary(x => x.Id, x => x.TaskId);
            var linkEnds = links.ToDictionary(l => l.Id, l => new[] { l.FromTaskId, l.ToTaskId });
            var byTask = rows
                .SelectMany(r => (r.Entity == TaskEntity ? [r.EntityId]
                    : r.Entity == NoteEntity ? [noteTask[r.EntityId]]
                    : r.Entity == TaskLabelEntity ? [labelTask[r.EntityId]]
                    : linkEnds[r.EntityId]).Distinct().Select(t => (Task: t, Row: r)))
                .ToLookup(x => x.Task, x => x.Row);
            foreach (var id in ids)
            {
                // newest first, as RowsForAsync returns them
                var own = byTask[id].Where(r => r.Entity == TaskEntity).ToList();
                if (own.Count == 0)
                    continue;
                var last = own.FirstOrDefault(r => r.Op == "create" || ChangesMoreThanRecompute(r.Changed)) ?? own[0];
                // a write's tokens are copied onto each of its rows: counted once per write; another task's readiness recompute is not
                // this task's tokens
                var tokens = byTask[id].Where(r => r.Agent != OwnerAgent && !IsFlipOnly(r))
                    .GroupBy(r => r.WriteId ?? -r.Seq).Sum(g => g.First().Tokens ?? 0);
                result[id] = new TaskProvenance(ProvenanceOf(own[^1]), ProvenanceOf(last), own.Count, tokens);
            }

            return result;
        }, ct);
    }

    public Task<IReadOnlyDictionary<long, ProjectCreation>> ProjectCreationsAsync(IReadOnlyList<long> projectIds,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(projectIds);
        var asked = projectIds.Distinct().ToList();
        if (asked.Count == 0)
            return Task.FromResult<IReadOnlyDictionary<long, ProjectCreation>>(new Dictionary<long, ProjectCreation>());
        return ReadAsync<IReadOnlyDictionary<long, ProjectCreation>>(async (db, c) =>
        {
            var rows = await ChangeLogReader.ProjectOriginsAsync(Connection(db), ProjectEntity, asked, c)
                .ConfigureAwait(false);
            var result = new Dictionary<long, ProjectCreation>();
            foreach (var r in rows)
                if (r.Entity == ProjectEntity && r.Op == "create")
                    result[r.EntityId] = new ProjectCreation(r.At, ProvenanceOf(r));
                else if (r.ProjectId is { } project)
                    result.TryAdd(project, new ProjectCreation(r.At, null));
            return result;
        }, ct);
    }

    public Task<ChangedTaskIds> ChangedTaskIdsAsync(long afterSeq, long untilSeq, int limit, CancellationToken ct)
    {
        if (limit is < 1 or > MaxLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxLimit}");
        string[] entities = [TaskEntity, NoteEntity, TaskLabelEntity, LinkEntity];
        return ReadAsync(async (db, c) =>
        {
            var conn = Connection(db);
            // a position past the newest row would let a row committed later fall behind the caller's next afterSeq
            var until = Math.Min(untilSeq, await ChangeLogReader.NewestSeqAsync(conn, c).ConfigureAwait(false));
            var ids = new List<long>();
            var seen = new HashSet<long>();
            var from = afterSeq;
            while (from < until)
            {
                var rows = await ChangeLogReader.BetweenAsync(conn, from, until, entities, ChangedChunk, c)
                    .ConfigureAwait(false);
                foreach (var row in rows)
                    foreach (var id in TasksOf(row))
                        if (seen.Add(id))
                        {
                            if (ids.Count == limit)
                                return new ChangedTaskIds(ids, until, true);
                            ids.Add(id);
                        }

                if (rows.Count < ChangedChunk)
                    break;
                from = rows[^1].Seq;
            }

            return new ChangedTaskIds(ids, Math.Max(until, afterSeq), false);
        }, ct);
    }

    public Task<ActivityPage> ActivityAsync(IReadOnlyList<string>? projectKeys, long? beforeSeq, int limit,
        AuthorKind? author,
        IReadOnlyCollection<long>? visibleOrgs, CancellationToken ct)
    {
        if (limit is < 1 or > MaxActivityLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxActivityLimit}");
        if (author is { } a)
            Defined(a);
        // the task-scoped entities only: a project row is mostly its task counter moving on each create
        string[] entities = [TaskEntity, NoteEntity, TaskLabelEntity, LinkEntity];
        return ReadAsync(async (db, c) =>
        {
            var keys = await db.Projects.Select(p => new { p.Id, p.Key }).ToDictionaryAsync(p => p.Id, p => p.Key, c)
                .ConfigureAwait(false);
            List<long>? projectIds = null;
            if (projectKeys is not null)
            {
                var wanted = projectKeys.ToHashSet(StringComparer.Ordinal);
                projectIds = [.. keys.Where(k => wanted.Contains(k.Value)).Select(k => k.Key)];
            }

            // a link's row carries its From task's project: a link ending in a scoped project is that project's activity too
            (string, IReadOnlyCollection<long>)? into = null;
            if (projectIds is not null)
            {
                var scoped = projectIds;
                into = (LinkEntity, await db.Links
                    .Where(l => db.Tasks.Any(t => t.Id == l.ToTaskId && scoped.Contains(t.ProjectId)))
                    .Select(l => l.Id).ToListAsync(c).ConfigureAwait(false));
            }

            var rows = await ChangeLogReader.BeforeAsync(Connection(db), entities, projectIds, beforeSeq, limit + 1, c,
                author is null ? null : OwnerAgent, author == AuthorKind.Agent, into).ConfigureAwait(false);
            var page = rows.Take(limit).ToList();
            // a link from a task outside the visible organisations reads from its visible end: the other end by its display id only
            var hidden = new HashSet<long>();
            if (visibleOrgs is not null)
            {
                var visible = visibleOrgs.ToList();
                var ends = page.Where(r => r.Entity == LinkEntity).SelectMany(TasksOf).Distinct().ToList();
                hidden = (await db.Tasks.Where(t => ends.Contains(t.Id) && !visible.Contains(t.OrgId)).Select(t => t.Id)
                        .ToListAsync(c).ConfigureAwait(false))
                    .ToHashSet();
            }

            var items = await HistoryItemsAsync(db, page, id => hidden.Count > 0 && !hidden.Contains(id), c)
                .ConfigureAwait(false);
            var owners = page.Select(r =>
                    TasksOf(r) is var ends && r.Entity == LinkEntity && hidden.Contains(ends[0]) ? ends[1] : ends[0])
                .ToList();
            var ownerIds = owners.Distinct().ToList();
            var owned = await db.Tasks.Where(t => ownerIds.Contains(t.Id))
                .Select(t => new { t.Id, t.ProjectId, t.Number }).ToDictionaryAsync(t => t.Id, c).ConfigureAwait(false);
            return new ActivityPage([
                .. page.Select((r, i) =>
                {
                    var o = owned[owners[i]];
                    var project = owners[i] == TasksOf(r)[0] ? r.ProjectId : o.ProjectId;
                    return new ActivityItem(items[i], DisplayId(keys[o.ProjectId], o.Number),
                        project is { } p && keys.TryGetValue(p, out var k) ? k : "");
                })
            ], rows.Count > limit);
        }, ct);
    }

    /// <summary>A link belongs to both ends (From first). Read from <c>After</c>: those ids never change.</summary>
    private static long[] TasksOf(ChangeRow row)
    {
        if (row.Entity == TaskEntity)
            return [row.EntityId];
        using var doc = JsonDocument.Parse(row.After);
        var after = doc.RootElement;
        return row.Entity == LinkEntity
            ? [after.GetProperty("fromTaskId").GetInt64(), after.GetProperty("toTaskId").GetInt64()]
            : [after.GetProperty("taskId").GetInt64()];
    }

    private static bool ChangesMoreThanRecompute(string? changed)
    {
        if (changed is null)
            return false;
        using var doc = JsonDocument.Parse(changed);
        return doc.RootElement.EnumerateArray().Any(x => !RecomputeFields.Contains(x.GetProperty("f").GetString()!));
    }

    private static Provenance ProvenanceOf(ChangeRow r)
    {
        return new Provenance(r.At, r.Agent, r.Session, r.Account, r.Model, r.Tokens);
    }
}