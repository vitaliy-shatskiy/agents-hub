using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Persistence;
using AgentsHub.Ubt.Readiness;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Ubt;

/// <summary>
///     The UBT module over the hub store: every write goes through <see cref="HubWriter" />, every read through
///     <see cref="HubReader" />.
/// </summary>
public sealed partial class UbtService : IUbtService
{
    private const string OwnerAgent = "owner";
    private const string ByAgentLabel = "by-agent";
    private const string NeedsOwnerLabel = "needs-owner";
    private const int MaxLimit = 200;
    private const int MaxFindLimit = 50;

    /// <summary>
    ///     Hits over task text and note text (a note hit counts for its task), one row per task with its best rank; the bare
    ///     <c>h.Snippet</c> comes from the row holding <c>min(h.Rank)</c> (SQLite's min/max bare-column rule).
    /// </summary>
    private const string FindSql = """
                                   SELECT p.Key, t.Number, t.Title, t.Status, h.Snippet, min(h.Rank), count(*) OVER () AS Total, t.UpdatedAt
                                   FROM (
                                       SELECT ubt_TaskFts.rowid AS TaskId, ubt_TaskFts.rank AS Rank, snippet(ubt_TaskFts, -1, '[', ']', '...', 12) AS Snippet
                                       FROM ubt_TaskFts WHERE ubt_TaskFts MATCH $query
                                       UNION ALL
                                       SELECT n.TaskId, ubt_TaskNoteFts.rank, snippet(ubt_TaskNoteFts, -1, '[', ']', '...', 12)
                                       FROM ubt_TaskNoteFts JOIN ubt_TaskNote n ON n.Id = ubt_TaskNoteFts.rowid WHERE ubt_TaskNoteFts MATCH $query AND n.HiddenByUndo = 0
                                   ) h
                                   JOIN ubt_Task t ON t.Id = h.TaskId
                                   JOIN ubt_Project p ON p.Id = t.ProjectId
                                   WHERE $projectId IS NULL OR t.ProjectId = $projectId
                                   GROUP BY t.Id
                                   ORDER BY min(h.Rank), t.Id
                                   LIMIT $limit
                                   """;

    private static readonly string TaskEntity = typeof(TaskItem).GetCustomAttribute<LogEntityAttribute>()!.Name;
    private static readonly string NoteEntity = typeof(TaskNote).GetCustomAttribute<LogEntityAttribute>()!.Name;
    private static readonly string ProjectEntity = typeof(Project).GetCustomAttribute<LogEntityAttribute>()!.Name;

    private static readonly string[] ReadinessTypes =
        [LinkTypes.Blocks, LinkTypes.ConditionalBlocks, LinkTypes.ParentChild, LinkTypes.WaitsFor];

    private readonly HubReader _reader;
    private readonly TimeProvider _time;

    private readonly HubWriter _writer;

    /// <summary><param name="time">The clock of reads that compare with now.</param></summary>
    public UbtService(HubWriter writer, HubReader reader, TimeProvider time)
    {
        _writer = writer;
        _reader = reader;
        _time = time;
        writer.Register<UbtDbContext>(o => new UbtDbContext(o));
    }

    public Task<long> CreateOrgAsync(string name, DataClass cls, ChangeContext ctx, CancellationToken ct)
    {
        Required(name, "org name");
        Defined(cls);
        return WriteAsync(ctx, async (db, _, c) =>
        {
            var org = new Org { Name = name.Trim(), DataClass = cls };
            db.Orgs.Add(org);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return org.Id;
        }, ct);
    }

    public Task<ProjectView> CreateProjectAsync(long orgId, string key, string name, ChangeContext ctx,
        CancellationToken ct)
    {
        ValidProject(key, name);
        return WriteAsync(ctx, async (db, _, c) =>
        {
            if (!await db.Orgs.AnyAsync(o => o.Id == orgId, c).ConfigureAwait(false))
                throw NotFoundException.Of($"org #{orgId}");
            return ToView(await AddProjectAsync(db, orgId, key, name, ctx, c).ConfigureAwait(false));
        }, ct);
    }

    public Task<ProjectView> AddProjectAsync(NewProject p, ChangeContext ctx, CancellationToken ct)
    {
        Required(p.Org, "org name");
        Defined(p.DataClass);
        ValidProject(p.Key, p.Name);
        var repoPath = p.RepoPath is null ? null : FullRepoPath(p.RepoPath);
        var orgName = p.Org.Trim();
        return WriteAsync(ctx, async (db, _, c) =>
        {
            var org = await db.Orgs.Where(o => o.Name == orgName).OrderBy(o => o.Id).FirstOrDefaultAsync(c)
                .ConfigureAwait(false);
            if (org is null)
            {
                org = new Org { Name = orgName, DataClass = p.DataClass };
                db.Orgs.Add(org);
                await db.SaveChangesAsync(c).ConfigureAwait(false);
            }
            else if (org.DataClass != p.DataClass)
            {
                throw new RefusedException($"org {orgName} is {org.DataClass}, not {p.DataClass}");
            }

            var project = await AddProjectAsync(db, org.Id, p.Key, p.Name, ctx, c).ConfigureAwait(false);
            if (repoPath is not null)
                await AddRepoAsync(db, project, repoPath, c).ConfigureAwait(false);
            return ToView(project);
        }, ct);
    }

    public Task<long> AddRepoAsync(string projectKey, string path, ChangeContext ctx, CancellationToken ct)
    {
        var full = FullRepoPath(path);
        return WriteAsync(ctx, async (db, _, c) =>
            await AddRepoAsync(db, await ProjectAsync(db, projectKey, c).ConfigureAwait(false), full, c)
                .ConfigureAwait(false), ct);
    }

    public Task<ProjectView?> ProjectForPathAsync(string cwd, CancellationToken ct)
    {
        Required(cwd, "path");
        var dir = NormalizePath(cwd);
        return ReadAsync(async (db, c) =>
        {
            // yagni: reads every repo row (one per checkout, tens); a SQL prefix match when that grows
            var repos = await db.Repos.Select(r => new { r.Path, r.ProjectId }).ToListAsync(c).ConfigureAwait(false);
            var best = repos.Where(r => RepoProjects.IsSameOrUnder(dir, r.Path)).MaxBy(r => r.Path.Length);
            if (best is null)
                return null;
            return ToView(await db.Projects.SingleAsync(p => p.Id == best.ProjectId, c).ConfigureAwait(false));
        }, ct);
    }

    public Task<IReadOnlyList<RepoProjectView>> RepoProjectsAsync(IReadOnlyCollection<long> orgs, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(orgs);
        var visible = orgs.Distinct().ToList();
        return ReadAsync<IReadOnlyList<RepoProjectView>>(async (db, c) =>
            await db.Repos.Where(r => visible.Contains(r.OrgId)).Join(db.Projects, r => r.ProjectId, p => p.Id,
                    (r, p) => new { r.Id, r.Path, p.Key })
                .OrderBy(x => x.Id).Select(x => new RepoProjectView(x.Path, x.Key)).ToListAsync(c)
                .ConfigureAwait(false), ct);
    }

    public Task<IReadOnlyList<OrgView>> OrgsAsync(CancellationToken ct)
    {
        return ReadAsync<IReadOnlyList<OrgView>>(async (db, c) => await db.Orgs.OrderBy(o => o.Id)
            .Select(o => new OrgView(o.Id, o.Name, o.DataClass))
            .ToListAsync(c).ConfigureAwait(false), ct);
    }

    public Task<IReadOnlyList<ProjectView>> ProjectsAsync(CancellationToken ct)
    {
        return ReadAsync<IReadOnlyList<ProjectView>>(async (db, c) =>
            [.. (await db.Projects.OrderBy(p => p.Key).ToListAsync(c).ConfigureAwait(false)).Select(ToView)], ct);
    }

    public Task<TaskView> CreateTaskAsync(NewTask t, ChangeContext ctx, CancellationToken ct)
    {
        Required(t.Title, "title");
        ValidType(t.Type);
        Defined(t.Priority);
        Defined(t.Status);
        if (t.Size is { } size)
            Defined(size);
        // the one home of the rule for every client; the importer writes its own rows and keeps old tasks
        if (t.Priority <= Priority.P1 && string.IsNullOrWhiteSpace(t.Acceptance))
            throw new RefusedException(
                $"a {t.Priority} task needs acceptance criteria: add it with --acceptance \"AC1: WHEN ... SHALL ... check: ...\"");
        var labels = (t.Labels ?? []).Append(ctx.Agent == OwnerAgent ? null : ByAgentLabel).OfType<string>()
            .Distinct(StringComparer.Ordinal).ToList();
        labels.ForEach(ValidLabel);
        var notes = t.Notes ?? [];
        foreach (var n in notes)
            Required(n, "note");
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var project = await ProjectAsync(db, t.ProjectKey, c).ConfigureAwait(false);
            var task = new TaskItem
            {
                OrgId = project.OrgId, ProjectId = project.Id, Number = project.NextNumber, Type = t.Type,
                Title = t.Title, Status = t.Status,
                Priority = t.Priority, Size = t.Size, Description = t.Description, Acceptance = t.Acceptance,
                ClosedAt = IsClosed(t.Status) ? now : null,
                CreatedAt = now, UpdatedAt = now
            };
            // the writer runs one transaction at a time, so this read-increment cannot race
            project.NextNumber++;
            db.Tasks.Add(task);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            foreach (var labelId in await EnsureLabelsAsync(db, labels, c).ConfigureAwait(false))
                db.TaskLabels.Add(new TaskLabel
                { TaskId = task.Id, LabelId = labelId, OrgId = task.OrgId, ProjectId = task.ProjectId });
            foreach (var n in notes)
                AddNote(db, task, n, now);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            if (await DiscoveredFromAsync(db, t, ctx, c).ConfigureAwait(false) is { } origin)
                await ApplyLinkAsync(db, task, origin, LinkTypes.DiscoveredFrom, c).ConfigureAwait(false);
            return await ViewAsync(db, task, c).ConfigureAwait(false);
        }, ct);
    }

    public Task<TaskView> GetTaskAsync(TaskRef r, CancellationToken ct)
    {
        return ReadAsync(
            async (db, c) =>
                await ViewAsync(db, await FindAsync(db, r, c).ConfigureAwait(false), c).ConfigureAwait(false), ct);
    }

    public async Task<IReadOnlyList<TaskView>> ListAsync(TaskQuery q, CancellationToken ct)
    {
        return (await PageAsync(q, false, ct).ConfigureAwait(false)).Tasks;
    }

    public Task<TaskPage> ListPageAsync(TaskQuery q, CancellationToken ct)
    {
        return PageAsync(q, true, ct);
    }

    public Task<TaskView> UpdateTaskAsync(TaskRef r, TaskPatch p, long expectedRevision, ChangeContext ctx,
        CancellationToken ct)
    {
        if (p.Title is not null)
            Required(p.Title, "title");
        if (p.Type is not null)
            ValidType(p.Type);
        if (p.Priority is { } priority)
            Defined(priority);
        if (p.Size is { } size)
            Defined(size);
        var clear = (p.Clear ?? []).ToHashSet();
        foreach (var field in clear)
        {
            Defined(field);
            if (IsSet(p, field))
                throw new RefusedException($"{field} is both set and cleared");
        }

        return WriteAsync(ctx, async (db, now, c) =>
        {
            var task = await FindAsync(db, r, c).ConfigureAwait(false);
            CheckRevision(task, expectedRevision);
            task.Title = p.Title ?? task.Title;
            task.Type = p.Type ?? task.Type;
            task.Priority = p.Priority ?? task.Priority;
            task.Size = p.Size ?? task.Size;
            task.Hours = p.Hours ?? task.Hours;
            task.Description = p.Description ?? task.Description;
            task.Design = p.Design ?? task.Design;
            task.Acceptance = p.Acceptance ?? task.Acceptance;
            task.DeferUntil = p.DeferUntil ?? task.DeferUntil;
            task.DueAt = p.DueAt ?? task.DueAt;
            foreach (var field in clear)
                Clear(task, field);
            return await SaveAsync(db, task, now, c).ConfigureAwait(false);
        }, ct);
    }

    public Task<TaskView> SetStatusAsync(TaskRef r, ItemStatus s, long? expectedRevision, string? reason,
        ChangeContext ctx, CancellationToken ct,
        string? note = null)
    {
        Defined(s);
        if (note is not null)
            Required(note, "note");
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var task = await FindAsync(db, r, c).ConfigureAwait(false);
            if (expectedRevision is { } revision)
                CheckRevision(task, revision);
            await ApplyStatusAsync(db, task, s, reason, note, now, c).ConfigureAwait(false);
            return await SaveAsync(db, task, now, c).ConfigureAwait(false);
        }, ct);
    }

    public Task<IReadOnlyList<TaskView>> SetStatusManyAsync(IReadOnlyList<TaskRef> refs, ItemStatus s, string? reason,
        string? note, ChangeContext ctx,
        CancellationToken ct)
    {
        if (refs is not { Count: > 0 })
            throw new RefusedException("no task to change");
        Defined(s);
        if (note is not null)
            Required(note, "note");
        return WriteAsync<IReadOnlyList<TaskView>>(ctx, async (db, now, c) =>
        {
            var tasks = new List<TaskItem>();
            foreach (var r in refs)
                tasks.Add(await FindAsync(db, r, c).ConfigureAwait(false));
            tasks = [.. tasks.DistinctBy(t => t.Id)];
            foreach (var task in tasks)
                await ApplyStatusAsync(db, task, s, reason, note, now, c).ConfigureAwait(false);
            foreach (var task in tasks.Where(t => db.Entry(t).State == EntityState.Modified))
                task.UpdatedAt = now;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return await ViewsAsync(db, tasks, c).ConfigureAwait(false);
        }, ct);
    }

    public Task<TaskView> ClaimAsync(TaskRef r, bool force, ChangeContext ctx, CancellationToken ct)
    {
        var who = ctx.Session ?? ctx.Agent ?? throw new RefusedException("a claim needs a session or an agent");
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var task = await FindAsync(db, r, c).ConfigureAwait(false);
            if (IsClosed(task.Status))
                throw new RefusedException($"{r.Text} is {ItemStatusConverter.ToText(task.Status)}");
            RefuseOthersClaim(task, who, force);
            task.ClaimedBy = who;
            task.Status = ItemStatus.InProgress;
            return await SaveAsync(db, task, now, c).ConfigureAwait(false);
        }, ct);
    }

    public Task<TaskView> ReleaseAsync(TaskRef r, bool force, ChangeContext ctx, CancellationToken ct)
    {
        var who = ctx.Session ?? ctx.Agent;
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var task = await FindAsync(db, r, c).ConfigureAwait(false);
            ApplyRelease(task, r, who, force);
            return await SaveAsync(db, task, now, c).ConfigureAwait(false);
        }, ct);
    }

    public Task<IReadOnlyList<string>> ClaimersAsync(CancellationToken ct)
    {
        return ReadAsync<IReadOnlyList<string>>(async (db, c) => await db.Tasks
            .Where(t => t.ClaimedBy != null && t.Status != ItemStatus.Done && t.Status != ItemStatus.Dropped)
            .Select(t => t.ClaimedBy!).Distinct().ToListAsync(c).ConfigureAwait(false), ct);
    }

    public Task<IReadOnlyList<string>> ReleaseClaimsAsync(string claimer, string note, long? quietAfterSeq,
        ChangeContext ctx, CancellationToken ct, Func<bool>? stillIdle = null)
    {
        Required(claimer, "claimer");
        Required(note, "note");
        return WriteAsync<IReadOnlyList<string>>(ctx, async (db, now, c) =>
        {
            // inside the single writer: a row the claimer wrote after the caller's read means it is active
            if ((quietAfterSeq is { } after && await ChangeLogReader.WroteAfterAsync(Connection(db), claimer, after, c)
                    .ConfigureAwait(false))
                || stillIdle?.Invoke() == false)
                return [];
            var tasks = await db.Tasks.Where(t =>
                    t.ClaimedBy == claimer && t.Status != ItemStatus.Done && t.Status != ItemStatus.Dropped)
                .ToListAsync(c).ConfigureAwait(false);
            foreach (var task in tasks)
            {
                task.ClaimedBy = null;
                // a waiting or deferred task keeps its status: only the claim's own in progress goes back to open
                if (task.Status == ItemStatus.InProgress)
                    task.Status = ItemStatus.Open;
                task.UpdatedAt = now;
                AddNote(db, task, note, now);
            }

            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return [.. (await ViewsAsync(db, tasks, c).ConfigureAwait(false)).Select(v => v.DisplayId)];
        }, ct);
    }

    public Task<long> AddNoteAsync(TaskRef r, string text, ChangeContext ctx, CancellationToken ct)
    {
        Required(text, "note");
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var note = AddNote(db, await FindAsync(db, r, c).ConfigureAwait(false), text, now);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return note.Id;
        }, ct);
    }

    public Task<IReadOnlyList<NoteView>> NotesAsync(TaskRef r, CancellationToken ct)
    {
        return ReadAsync<IReadOnlyList<NoteView>>(async (db, c) =>
        {
            var task = await FindAsync(db, r, c).ConfigureAwait(false);
            var notes = await db.Notes.Where(n => n.TaskId == task.Id && !n.HiddenByUndo).OrderBy(n => n.Id)
                .ToListAsync(c).ConfigureAwait(false);
            var creates = await ChangeLogReader
                .CreatesAsync(Connection(db), NoteEntity, [.. notes.Select(n => n.Id)], c).ConfigureAwait(false);
            var by = creates.ToDictionary(x => x.EntityId, x => x.Session ?? x.Agent);
            return [.. notes.Select(n => new NoteView(n.Id, n.Text, n.CreatedAt, by.GetValueOrDefault(n.Id)))];
        }, ct);
    }

    public Task SetLabelAsync(TaskRef r, string label, bool present, ChangeContext ctx, CancellationToken ct)
    {
        ValidLabel(label);
        return WriteAsync(ctx, async (db, _, c) =>
        {
            await ApplyLabelAsync(db, await FindAsync(db, r, c).ConfigureAwait(false), label, present, c)
                .ConfigureAwait(false);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return true;
        }, ct);
    }

    public Task<TaskView?> TaskAsOfAsync(TaskRef r, DateTimeOffset at, CancellationToken ct)
    {
        return ReadAsync(async (db, c) =>
        {
            var task = await FindAsync(db, r, c).ConfigureAwait(false);
            var row = await ChangeLogReader.LatestAtAsync(Connection(db), TaskEntity, task.Id, at, c)
                .ConfigureAwait(false);
            if (row is null)
                return null;
            var then = ChangeLogReader.Materialize<TaskItem>(db.Model, row.After);
            var key = await db.Projects.Where(p => p.Id == then.ProjectId).Select(p => p.Key).SingleAsync(c)
                .ConfigureAwait(false);
            return (TaskView?)ToView(then, key, []);
        }, ct);
    }

    public Task<IReadOnlyDictionary<string, long>> TaskOrgsAsync(IReadOnlyList<string> displayIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(displayIds);
        var given = displayIds.ToHashSet(StringComparer.Ordinal);
        var wanted = DisplayIds(displayIds);
        return ReadAsync<IReadOnlyDictionary<string, long>>(async (db, c) =>
        {
            if (wanted.Count == 0)
                return new Dictionary<string, long>(StringComparer.Ordinal);
            var keys = wanted.Select(w => w.Key).Distinct().ToList();
            var projects = await db.Projects.Where(p => keys.Contains(p.Key))
                .ToDictionaryAsync(p => p.Id, p => p.Key, c).ConfigureAwait(false);
            var projectIds = projects.Keys.ToList();
            var numbers = wanted.Select(w => w.Number).Distinct().ToList();
            var tasks = await db.Tasks.Where(t => projectIds.Contains(t.ProjectId) && numbers.Contains(t.Number))
                .Select(t => new { t.ProjectId, t.Number, t.OrgId }).ToListAsync(c).ConfigureAwait(false);
            // DEMO-07 parses as DEMO-7: only the exact spelling names the task
            return tasks.Select(t => (Id: DisplayId(projects[t.ProjectId], t.Number), t.OrgId))
                .Where(t => given.Contains(t.Id))
                .ToDictionary(t => t.Id, t => t.OrgId, StringComparer.Ordinal);
        }, ct);
    }

    public Task<IReadOnlyList<TaskView>> TasksByDisplayIdAsync(IReadOnlyList<string> displayIds, DateTimeOffset? at,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(displayIds);
        var wanted = DisplayIds(displayIds);
        return ReadAsync<IReadOnlyList<TaskView>>(async (db, c) =>
        {
            if (wanted.Count == 0)
                return [];
            var keys = wanted.Select(w => w.Key).Distinct().ToList();
            var projects = await db.Projects.Where(p => keys.Contains(p.Key))
                .ToDictionaryAsync(p => p.Id, p => p.Key, c).ConfigureAwait(false);
            var projectIds = projects.Keys.ToList();
            var numbers = wanted.Select(w => w.Number).Distinct().ToList();
            var tasks = (await db.Tasks.Where(t => projectIds.Contains(t.ProjectId) && numbers.Contains(t.Number))
                    .ToListAsync(c).ConfigureAwait(false))
                .Where(t => wanted.Contains((projects[t.ProjectId], t.Number))).OrderBy(t => t.Id).ToList();
            if (at is not { } instant)
                return await ViewsAsync(db, tasks, c).ConfigureAwait(false);
            var views = new List<TaskView>();
            foreach (var chunk in tasks.Chunk(ChangeLogReader.MaxStatesAt))
            {
                var states = await ChangeLogReader
                    .StatesAtAsync(Connection(db), TaskEntity, [.. chunk.Select(t => t.Id)], instant, c)
                    .ConfigureAwait(false);
                foreach (var t in chunk)
                    if (states.TryGetValue(t.Id, out var row))
                    {
                        var then = ChangeLogReader.Materialize<TaskItem>(db.Model, row.After);
                        views.Add(ToView(then,
                            projects.TryGetValue(then.ProjectId, out var key) ? key : projects[t.ProjectId], []));
                    }
            }

            return views;
        }, ct);
    }

    public Task<long> AddLinkAsync(TaskRef from, TaskRef to, string type, ChangeContext ctx, CancellationToken ct)
    {
        if (!LinkTypes.IsValid(type))
            throw new RefusedException($"link type '{type}' must be lower-kebab, 2-40 characters");
        return WriteAsync(ctx, async (db, _, c) =>
        {
            var a = await FindAsync(db, from, c).ConfigureAwait(false);
            var b = await FindAsync(db, to, c).ConfigureAwait(false);
            if (a.Id == b.Id)
                throw new RefusedException($"{from.Text} cannot link to itself");
            return await ApplyLinkAsync(db, a, b, type, c).ConfigureAwait(false);
        }, ct);
    }

    public Task RemoveLinkAsync(long linkId, ChangeContext ctx, CancellationToken ct)
    {
        return WriteAsync(ctx, async (db, _, c) =>
        {
            var link = await db.Links.SingleOrDefaultAsync(l => l.Id == linkId, c).ConfigureAwait(false)
                       ?? throw NotFoundException.Of($"link #{linkId}");
            await ApplyUnlinkAsync(db, link, c).ConfigureAwait(false);
            return true;
        }, ct);
    }

    public Task<int> RepairBlockedAsync(ChangeContext ctx, CancellationToken ct)
    {
        return WriteAsync(ctx, async (db, _, c) =>
        {
            var edges = await ReadinessEdgesAsync(db, c).ConfigureAwait(false);
            var linked = edges.SelectMany(e => new[] { e.From, e.To }).Distinct().ToList();
            // every link endpoint is loaded, so each computed flag is exact; an unlinked task is never blocked
            var tasks = await db.Tasks.Where(t => t.IsBlocked || linked.Contains(t.Id)).ToListAsync(c)
                .ConfigureAwait(false);
            var changed = Apply(tasks,
                ReadinessCalculator.Compute(tasks.ToDictionary(t => t.Id, t => t.Status), edges));
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return changed;
        }, ct);
    }

    public Task<IReadOnlyList<string>> ExplainBlockedAsync(TaskRef r, CancellationToken ct)
    {
        return ReadAsync<IReadOnlyList<string>>(async (db, c) =>
        {
            var task = await FindAsync(db, r, c).ConfigureAwait(false);
            if (IsClosed(task.Status))
                return [];
            var edges = await ReadinessEdgesAsync(db, c).ConfigureAwait(false);
            var ids = InputsFor([task.Id], edges);
            var rows = await db.Tasks.Where(t => ids.Contains(t.Id))
                .Join(db.Projects, t => t.ProjectId, p => p.Id, (t, p) => new { t.Id, t.Status, p.Key, t.Number })
                .ToDictionaryAsync(x => x.Id, c).ConfigureAwait(false);
            return ReadinessCalculator.Explain(task.Id, rows.ToDictionary(x => x.Key, x => x.Value.Status), edges,
                id => DisplayId(rows[id].Key, rows[id].Number));
        }, ct);
    }

    public async Task<IReadOnlyList<TaskView>> ReadyAsync(string projectKey, int limit, CancellationToken ct)
    {
        return (await ReadyPageAsync(projectKey, limit, false, ct).ConfigureAwait(false)).Tasks;
    }

    public Task<TaskPage> ReadyPageAsync(string projectKey, int limit, CancellationToken ct)
    {
        return ReadyPageAsync(projectKey, limit, true, ct);
    }

    public Task<IReadOnlyList<LinkView>> LinksAsync(TaskRef r, CancellationToken ct)
    {
        return ReadAsync<IReadOnlyList<LinkView>>(async (db, c) =>
        {
            var task = await FindAsync(db, r, c).ConfigureAwait(false);
            var links = await db.Links.Where(l => !l.IsRemoved && (l.FromTaskId == task.Id || l.ToTaskId == task.Id))
                .OrderBy(l => l.Id).ToListAsync(c).ConfigureAwait(false);
            var ids = links.SelectMany(l => new[] { l.FromTaskId, l.ToTaskId }).Distinct().ToList();
            var display = await db.Tasks.Where(t => ids.Contains(t.Id))
                .Join(db.Projects, t => t.ProjectId, p => p.Id, (t, p) => new { t.Id, p.Key, t.Number })
                .ToDictionaryAsync(x => x.Id, x => DisplayId(x.Key, x.Number), c).ConfigureAwait(false);
            return [.. links.Select(l => new LinkView(l.Id, display[l.FromTaskId], display[l.ToTaskId], l.Type))];
        }, ct);
    }

    public Task<IReadOnlyList<ProjectLink>> ProjectLinksAsync(string projectKey, CancellationToken ct)
    {
        return ReadAsync<IReadOnlyList<ProjectLink>>(async (db, c) =>
        {
            var projectId = (await ProjectAsync(db, projectKey, c).ConfigureAwait(false)).Id;
            var rows = await (from l in db.Links
                              join f in db.Tasks on l.FromTaskId equals f.Id
                              join fp in db.Projects on f.ProjectId equals fp.Id
                              join t in db.Tasks on l.ToTaskId equals t.Id
                              join tp in db.Projects on t.ProjectId equals tp.Id
                              where !l.IsRemoved && f.ProjectId == projectId
                              orderby l.Id
                              select new
                              {
                                  l.Id, FromKey = fp.Key, FromNumber = f.Number, FromOrg = f.OrgId, ToKey = tp.Key,
                                  ToNumber = t.Number, ToOrg = t.OrgId, l.Type
                              })
                .ToListAsync(c).ConfigureAwait(false);
            return
            [
                .. rows.Select(r => new ProjectLink(r.Id, DisplayId(r.FromKey, r.FromNumber), r.FromOrg,
                    DisplayId(r.ToKey, r.ToNumber), r.ToOrg, r.Type))
            ];
        }, ct);
    }

    public async Task<IReadOnlyList<FindHit>> FindAsync(string query, string? projectKey, int limit,
        CancellationToken ct)
    {
        return (await FindPageAsync(query, projectKey, limit, ct).ConfigureAwait(false)).Hits;
    }

    public Task<FindPage> FindPageAsync(string query, string? projectKey, int limit, CancellationToken ct)
    {
        Required(query, "query");
        if (limit is < 1 or > MaxFindLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxFindLimit}");
        var match = FtsQuery(query);
        return ReadAsync(async (db, c) =>
        {
            long? projectId = projectKey is null
                ? null
                : (await ProjectAsync(db, projectKey, c).ConfigureAwait(false)).Id;
            using var cmd = Connection(db).CreateCommand();
            cmd.CommandText = FindSql;
            cmd.Parameters.AddWithValue("$query", match);
            cmd.Parameters.AddWithValue("$projectId", (object?)projectId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$limit", limit);
            using var r = await cmd.ExecuteReaderAsync(c).ConfigureAwait(false);
            var hits = new List<FindHit>();
            var total = 0L;
            while (await r.ReadAsync(c).ConfigureAwait(false))
            {
                hits.Add(new FindHit(DisplayId(r.GetString(0), r.GetInt64(1)), r.GetString(2),
                    ItemStatusConverter.FromText(r.GetString(3)),
                    r.GetString(4), r.GetDouble(5), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(7))));
                total = r.GetInt64(6);
            }

            return new FindPage(hits, (int)Math.Max(0, total - hits.Count));
        }, ct);
    }

    public Task<ChangeBatch> ChangesSinceAsync(string projectKey, long afterSeq, int limit, CancellationToken ct)
    {
        if (limit is < 1 or > MaxLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxLimit}");
        return ReadAsync(async (db, c) =>
        {
            var projectId = (await ProjectAsync(db, projectKey, c).ConfigureAwait(false)).Id;
            // one row past the page tells whether more follow
            var rows = await ChangeLogReader.SinceAsync(Connection(db), projectId, afterSeq, limit + 1, c)
                .ConfigureAwait(false);
            var page = rows.Take(limit).ToList();
            return new ChangeBatch(page, page.Count > 0 ? page[^1].Seq : afterSeq, rows.Count > limit);
        }, ct);
    }

    public Task<RecentChanges> RecentChangesAsync(string projectKey, long afterSeq, int limit, CancellationToken ct)
    {
        if (limit is < 1 or > MaxLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxLimit}");
        return ReadAsync(async (db, c) =>
        {
            var projectId = (await ProjectAsync(db, projectKey, c).ConfigureAwait(false)).Id;
            // one row past the page tells whether older rows were left out
            var rows = await ChangeLogReader.LatestSinceAsync(Connection(db), projectId, afterSeq, limit + 1, c)
                .ConfigureAwait(false);
            var page = rows.Take(limit).ToList();
            return new RecentChanges(page, page.Count > 0 ? page[0].Seq : afterSeq, rows.Count > limit);
        }, ct);
    }

    private static async Task<Project> AddProjectAsync(UbtDbContext db, long orgId, string key, string name,
        ChangeContext ctx, CancellationToken ct)
    {
        if (await db.Projects.AnyAsync(p => p.Key == key, ct).ConfigureAwait(false))
            throw new RefusedException($"project {key} exists");
        var project = new Project { OrgId = orgId, Key = key, Name = name.Trim(), Confirmed = ctx.Agent == OwnerAgent };
        // an unconfirmed project gets no colour slot until confirmed
        if (project.Confirmed)
            project.Colour =
                SlotText(NextSlot(await db.Projects.Select(p => p.Colour).ToListAsync(ct).ConfigureAwait(false)));
        db.Projects.Add(project);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return project;
    }

    private static async Task<long> AddRepoAsync(UbtDbContext db, Project project, string full, CancellationToken ct)
    {
        // the column is NOCASE, so this compares the way the unique index does
        if (await db.Repos.AnyAsync(r => r.Path == full, ct).ConfigureAwait(false))
            throw new RefusedException($"repo {full} is registered");
        var repo = new Repo { ProjectId = project.Id, OrgId = project.OrgId, Path = full };
        db.Repos.Add(repo);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return repo.Id;
    }

    private static void ValidProject(string key, string name)
    {
        if (key is null || !KeyPattern().IsMatch(key))
            throw new RefusedException($"project key '{key}' must match {KeyPattern()}");
        Required(name, "project name");
    }

    private static string FullRepoPath(string path)
    {
        Required(path, "repo path");
        var full = NormalizePath(path);
        if (!Path.IsPathFullyQualified(full))
            throw new RefusedException($"repo path '{path}' is not a full path");
        return full;
    }

    /// <summary>The task named, else with <c>FromClaim</c> the session's most recently changed in-progress claim; else null.</summary>
    private static async Task<TaskItem?> DiscoveredFromAsync(UbtDbContext db, NewTask t, ChangeContext ctx,
        CancellationToken ct)
    {
        if (t.DiscoveredFrom is { } named)
            return await FindAsync(db, named, ct).ConfigureAwait(false);
        if (!t.FromClaim || ctx.Session is not { } session)
            return null;
        return await db.Tasks.Where(x => x.ClaimedBy == session && x.Status == ItemStatus.InProgress)
            .OrderByDescending(x => x.UpdatedAt).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
    }

    private Task<TaskPage> PageAsync(TaskQuery q, bool count, CancellationToken ct)
    {
        if (q.Limit is < 1 or > MaxLimit)
            throw new RefusedException($"limit {q.Limit} is outside 1..{MaxLimit}");
        if (q.Label is not null)
            ValidLabel(q.Label);
        return ReadAsync(async (db, c) =>
        {
            // numbers repeat across projects: the keyset is (Number, Id), and AfterId 0 is a number-only position
            var tasks = q.AfterId == 0
                ? db.Tasks.Where(t => t.Number > q.AfterNumber)
                : db.Tasks.Where(t => t.Number > q.AfterNumber || (t.Number == q.AfterNumber && t.Id > q.AfterId));
            if (q.ProjectKey is not null)
            {
                var projectId = (await ProjectAsync(db, q.ProjectKey, c).ConfigureAwait(false)).Id;
                tasks = tasks.Where(t => t.ProjectId == projectId);
            }

            if (q.Statuses is { Count: > 0 } statuses)
                tasks = tasks.Where(t => statuses.Contains(t.Status));
            if (q.ClaimedBy is { } claimer)
                tasks = tasks.Where(t => t.ClaimedBy == claimer);
            if (q.Label is { } label)
                tasks = tasks.Where(t => db.TaskLabels.Any(x =>
                    x.TaskId == t.Id && !x.IsRemoved && db.Labels.Any(l => l.Id == x.LabelId && l.Name == label)));
            if (q.Grep is { Length: > 0 } grep)
            {
                var pattern = $"%{LikeEscape().Replace(grep, @"\$0")}%";
                tasks = tasks.Where(t => EF.Functions.Like(t.Title, pattern, @"\")
                                         || (t.Description != null && EF.Functions.Like(t.Description, pattern, @"\")));
            }

            var page = await tasks.OrderBy(t => t.Number).ThenBy(t => t.Id).Take(q.Limit).ToListAsync(c)
                .ConfigureAwait(false);
            // a separate statement: a write committed in between can shift the count by that write, never below zero
            var remaining = count ? Math.Max(0, await tasks.CountAsync(c).ConfigureAwait(false) - page.Count) : 0;
            return new TaskPage(await ViewsAsync(db, page, c).ConfigureAwait(false), remaining);
        }, ct);
    }

    /// <summary>
    ///     Sets the status and its closed fields, adds the note, and recomputes readiness when the task crosses closed;
    ///     the caller saves.
    /// </summary>
    private static async Task ApplyStatusAsync(UbtDbContext db, TaskItem task, ItemStatus s, string? reason,
        string? note, DateTimeOffset now, CancellationToken ct)
    {
        var crossesClosed = IsClosed(task.Status) != IsClosed(s);
        task.Status = s;
        if (IsClosed(s))
        {
            task.ClosedAt ??= now;
            task.ClosedReason = reason;
            task.ClaimedBy = null;
        }
        else
        {
            task.ClosedAt = null;
            task.ClosedReason = null;
        }

        if (note is not null)
            AddNote(db, task, note, now);
        // before the save, so the task's own flag lands in the same log row as its status
        if (crossesClosed)
            await RecomputeAsync(db, [task.Id], await ReadinessEdgesAsync(db, ct).ConfigureAwait(false), ct)
                .ConfigureAwait(false);
    }

    private static void ApplyRelease(TaskItem task, TaskRef r, string? who, bool force)
    {
        if (IsClosed(task.Status))
            throw new RefusedException($"{r.Text} is {ItemStatusConverter.ToText(task.Status)}");
        RefuseOthersClaim(task, who, force);
        task.ClaimedBy = null;
        task.Status = ItemStatus.Open;
    }

    private static async Task ApplyLabelAsync(UbtDbContext db, TaskItem task, string label, bool present,
        CancellationToken ct)
    {
        var live = await db.TaskLabels.Where(x => x.TaskId == task.Id && !x.IsRemoved)
            .Join(db.Labels.Where(l => l.Name == label), x => x.LabelId, l => l.Id, (x, _) => x)
            .SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (present && live is null)
        {
            var labelId = (await EnsureLabelsAsync(db, [label], ct).ConfigureAwait(false))[0];
            db.TaskLabels.Add(new TaskLabel
            { TaskId = task.Id, LabelId = labelId, OrgId = task.OrgId, ProjectId = task.ProjectId });
        }
        else if (!present && live is not null)
        {
            live.IsRemoved = true;
        }
    }

    private static HashSet<(string Key, long Number)> DisplayIds(IReadOnlyList<string> displayIds)
    {
        var wanted = new HashSet<(string Key, long Number)>();
        foreach (var id in displayIds)
        {
            var dash = id.LastIndexOf('-', StringComparison.Ordinal);
            if (dash > 0 &&
                long.TryParse(id.AsSpan(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0)
                wanted.Add((id[..dash], n));
        }

        return wanted;
    }

    /// <summary>
    ///     Links <paramref name="a" /> to <paramref name="b" /> (a live identical link is kept), recomputes readiness and
    ///     saves.
    /// </summary>
    private static async Task<long> ApplyLinkAsync(UbtDbContext db, TaskItem a, TaskItem b, string type,
        CancellationToken ct)
    {
        var live = await db.Links
            .Where(l => l.FromTaskId == a.Id && l.ToTaskId == b.Id && l.Type == type && !l.IsRemoved)
            .Select(l => (long?)l.Id).SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (live is { } existing)
            return existing;
        var link = new Link
        { FromTaskId = a.Id, ToTaskId = b.Id, OrgId = a.OrgId, ProjectId = a.ProjectId, Type = type };
        db.Links.Add(link);
        if (LinkTypes.AffectsReadiness(type))
        {
            var edges = await ReadinessEdgesAsync(db, ct).ConfigureAwait(false);
            var edge = new Edge(a.Id, b.Id, type);
            if (ReadinessCalculator.WouldCreateCycle(edges, edge))
                throw new LinkCycleException(a.Id, b.Id, type);
            await RecomputeAsync(db, [a.Id, b.Id], [.. edges, edge], ct).ConfigureAwait(false);
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return link.Id;
    }

    /// <summary>Marks the link removed, recomputes readiness and saves; a removed link changes nothing.</summary>
    private static async Task ApplyUnlinkAsync(UbtDbContext db, Link link, CancellationToken ct)
    {
        if (link.IsRemoved)
            return;
        link.IsRemoved = true;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        if (LinkTypes.AffectsReadiness(link.Type))
        {
            await RecomputeAsync(db, [link.FromTaskId, link.ToTaskId],
                await ReadinessEdgesAsync(db, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
    }

    private Task<TaskPage> ReadyPageAsync(string projectKey, int limit, bool count, CancellationToken ct)
    {
        if (limit is < 1 or > MaxLimit)
            throw new RefusedException($"limit {limit} is outside 1..{MaxLimit}");
        var now = _time.GetUtcNow();
        return ReadAsync(async (db, c) =>
        {
            var projectId = (await ProjectAsync(db, projectKey, c).ConfigureAwait(false)).Id;
            var ready = db.Tasks
                .Where(t => t.ProjectId == projectId && t.Status == ItemStatus.Open && !t.IsBlocked)
                .Where(t => t.DeferUntil == null || t.DeferUntil <= now)
                .Where(t => !db.TaskLabels.Any(x =>
                    x.TaskId == t.Id && !x.IsRemoved &&
                    db.Labels.Any(l => l.Id == x.LabelId && l.Name == NeedsOwnerLabel)));
            var page = await ready.OrderBy(t => t.Priority).ThenBy(t => t.Number).Take(limit).ToListAsync(c)
                .ConfigureAwait(false);
            // a separate statement, as in PageAsync: a write committed in between shifts the count by that write, never below zero
            var remaining = count ? Math.Max(0, await ready.CountAsync(c).ConfigureAwait(false) - page.Count) : 0;
            return new TaskPage(await ViewsAsync(db, page, c).ConfigureAwait(false), remaining);
        }, ct);
    }

    /// <summary>
    ///     Each whitespace-separated term as an FTS5 string (inner quotes doubled), so no user text is read as FTS5 syntax;
    ///     adjacent strings are an implicit AND.
    /// </summary>
    private static string FtsQuery(string text)
    {
        return string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(term => "\"" + term.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""));
    }

    private Task<T> WriteAsync<T>(ChangeContext ctx,
        Func<UbtDbContext, DateTimeOffset, CancellationToken, Task<T>> work, CancellationToken ct)
    {
        return _writer.WriteAsync(ctx, (s, c) => work(s.Db<UbtDbContext>(), s.Now, c), ct);
    }

    private Task<T> WriteScopedAsync<T>(ChangeContext ctx,
        Func<UbtDbContext, WriteScope, CancellationToken, Task<T>> work, CancellationToken ct)
    {
        return _writer.WriteAsync(ctx, (s, c) => work(s.Db<UbtDbContext>(), s, c), ct);
    }

    private Task<T> ReadAsync<T>(Func<UbtDbContext, CancellationToken, Task<T>> read, CancellationToken ct)
    {
        return _reader.ReadAsync(read, ct);
    }

    private static SqliteConnection Connection(UbtDbContext db)
    {
        return (SqliteConnection)db.Database.GetDbConnection();
    }

    private static async Task<List<Edge>> ReadinessEdgesAsync(UbtDbContext db, CancellationToken ct)
    {
        return await db.Links.Where(l => !l.IsRemoved && ReadinessTypes.Contains(l.Type))
            .Select(l => new Edge(l.FromTaskId, l.ToTaskId, l.Type)).ToListAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    ///     Recomputes the blocked flag of <paramref name="seeds" /> and of every task depending on them, transitively, and
    ///     changes only the tracked rows whose flag differs; the caller saves, so the log records each flip.
    /// </summary>
    private static async Task RecomputeAsync(UbtDbContext db, IEnumerable<long> seeds, IReadOnlyList<Edge> edges,
        CancellationToken ct)
    {
        var affected = Closure(seeds, ReadinessCalculator.Deps(edges).ToLookup(d => d.On, d => d.Dependent));
        var ids = InputsFor(affected, edges);
        // tracked: a task changed earlier in this write keeps its in-memory status
        var tasks = await db.Tasks.Where(t => ids.Contains(t.Id)).ToListAsync(ct).ConfigureAwait(false);
        var blocked = ReadinessCalculator.Compute(tasks.ToDictionary(t => t.Id, t => t.Status), edges);
        Apply([.. tasks.Where(t => affected.Contains(t.Id))], blocked);
    }

    /// <summary>Tasks whose status the targets' flags depend on: the targets, their parents transitively and all their direct blockers.</summary>
    private static List<long> InputsFor(IEnumerable<long> targets, IReadOnlyList<Edge> edges)
    {
        var deps = ReadinessCalculator.Deps(edges).ToList();
        var upstream = Closure(targets, deps.Where(d => d.Kind == "parent").ToLookup(d => d.Dependent, d => d.On));
        return [.. upstream.Concat(deps.Where(d => upstream.Contains(d.Dependent)).Select(d => d.On)).Distinct()];
    }

    private static HashSet<long> Closure(IEnumerable<long> start, ILookup<long, long> next)
    {
        var seen = new HashSet<long>();
        var stack = new Stack<long>(start);
        while (stack.Count > 0)
        {
            var id = stack.Pop();
            if (seen.Add(id))
                foreach (var n in next[id])
                    stack.Push(n);
        }

        return seen;
    }

    private static int Apply(IEnumerable<TaskItem> tasks, IReadOnlyDictionary<long, bool> blocked)
    {
        var changed = 0;
        foreach (var t in tasks.Where(t => t.IsBlocked != blocked[t.Id]))
        {
            t.IsBlocked = blocked[t.Id];
            changed++;
        }

        return changed;
    }

    private static string DisplayId(string key, long number)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{key}-{number}");
    }

    private static async Task<Project> ProjectAsync(UbtDbContext db, string key, CancellationToken ct)
    {
        return await db.Projects.SingleOrDefaultAsync(p => p.Key == key, ct).ConfigureAwait(false) ??
               throw NotFoundException.Of($"project {key}");
    }

    private static async Task<TaskItem> FindAsync(UbtDbContext db, TaskRef r, CancellationToken ct)
    {
        IQueryable<TaskItem> query;
        switch (r.Kind())
        {
            case TaskRefKind.Display:
                var (key, number) = r.Display();
                query = db.Tasks.Where(t =>
                    t.Number == number && db.Projects.Any(p => p.Id == t.ProjectId && p.Key == key));
                break;
            case TaskRefKind.Id:
                var id = r.Id();
                query = db.Tasks.Where(t => t.Id == id);
                break;
            default:
                throw new RefusedException($"unresolved placeholder {r.Text}");
        }

        return await query.SingleOrDefaultAsync(ct).ConfigureAwait(false) ??
               throw NotFoundException.Of($"task {r.Text}");
    }

    private static async Task<IReadOnlyList<long>> EnsureLabelsAsync(UbtDbContext db, IReadOnlyList<string> names,
        CancellationToken ct)
    {
        if (names.Count == 0)
            return [];
        var labels = await db.Labels.Where(l => names.Contains(l.Name))
            .ToDictionaryAsync(l => l.Name, StringComparer.Ordinal, ct).ConfigureAwait(false);
        var added = names.Where(n => !labels.ContainsKey(n)).Select(n => new Label { Name = n }).ToList();
        if (added.Count > 0)
        {
            db.Labels.AddRange(added);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            added.ForEach(l => labels.Add(l.Name, l));
        }

        return [.. names.Select(n => labels[n].Id)];
    }

    private static TaskNote AddNote(UbtDbContext db, TaskItem task, string text, DateTimeOffset now)
    {
        var note = new TaskNote
        { TaskId = task.Id, OrgId = task.OrgId, ProjectId = task.ProjectId, Text = text, CreatedAt = now };
        db.Notes.Add(note);
        return note;
    }

    /// <summary>Stamps <c>UpdatedAt</c> when the task changed, saves whatever the call changed, returns the fresh view.</summary>
    private static async Task<TaskView> SaveAsync(UbtDbContext db, TaskItem task, DateTimeOffset now,
        CancellationToken ct)
    {
        if (db.Entry(task).State == EntityState.Modified)
            task.UpdatedAt = now;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return await ViewAsync(db, task, ct).ConfigureAwait(false);
    }

    private static async Task<TaskView> ViewAsync(UbtDbContext db, TaskItem task, CancellationToken ct)
    {
        return (await ViewsAsync(db, [task], ct).ConfigureAwait(false))[0];
    }

    private static async Task<IReadOnlyList<TaskView>> ViewsAsync(UbtDbContext db, IReadOnlyList<TaskItem> tasks,
        CancellationToken ct)
    {
        var ids = tasks.Select(t => t.Id).ToList();
        var projectIds = tasks.Select(t => t.ProjectId).Distinct().ToList();
        var keys = await db.Projects.Where(p => projectIds.Contains(p.Id)).Select(p => new { p.Id, p.Key })
            .ToDictionaryAsync(p => p.Id, p => p.Key, ct).ConfigureAwait(false);
        var labels = (await db.TaskLabels.Where(x => !x.IsRemoved && ids.Contains(x.TaskId))
            .Join(db.Labels, x => x.LabelId, l => l.Id, (x, l) => new { x.TaskId, l.Name })
            .ToListAsync(ct).ConfigureAwait(false)).ToLookup(x => x.TaskId, x => x.Name);
        return [.. tasks.Select(t => ToView(t, keys[t.ProjectId], [.. labels[t.Id].Order(StringComparer.Ordinal)]))];
    }

    private static TaskView ToView(TaskItem t, string key, IReadOnlyList<string> labels)
    {
        return new TaskView(t.Id, DisplayId(key, t.Number), key, t.Type, t.Title, t.Status,
            t.IsBlocked && t.Status is ItemStatus.Open or ItemStatus.InProgress
                ? "blocked"
                : ItemStatusConverter.ToText(t.Status),
            t.IsBlocked, t.Priority, t.Size, t.Hours, t.Description, t.Design, t.Acceptance, t.DeferUntil, t.DueAt,
            t.ExternalSystem, t.ExternalId,
            t.ClaimedBy, t.ClosedAt, t.ClosedReason, labels, t.Revision, t.CreatedAt, t.UpdatedAt);
    }

    private static ProjectView ToView(Project p)
    {
        return new ProjectView(p.Id, p.OrgId, p.Key, p.Name, p.Confirmed, SlotOf(p.Colour));
    }

    private static void CheckRevision(TaskItem task, long expected)
    {
        if (task.Revision != expected)
            throw new ConcurrencyConflictException(TaskEntity, task.Id, currentRevision: task.Revision);
    }

    private static void RefuseOthersClaim(TaskItem task, string? who, bool force)
    {
        if (!force && task.ClaimedBy is { } other && other != who)
            throw new RefusedException($"claimed by {other}");
    }

    private static bool IsClosed(ItemStatus s)
    {
        return s is ItemStatus.Done or ItemStatus.Dropped;
    }

    private static string NormalizePath(string path)
    {
        return Path.TrimEndingDirectorySeparator(path.Trim());
    }

    private static void Required(string? value, string what)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new RefusedException($"{what} is empty");
    }

    private static void Defined<TEnum>(TEnum value) where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
            throw new RefusedException($"{value} is not a {typeof(TEnum).Name}");
    }

    private static void ValidType(string type)
    {
        if (type is null || !TypePattern().IsMatch(type))
            throw new RefusedException($"type '{type}' must match {TypePattern()}");
    }

    private static void ValidLabel(string label)
    {
        if (label is null || !LabelPattern().IsMatch(label))
            throw new RefusedException($"label '{label}' must match {LabelPattern()}");
    }

    [GeneratedRegex(@"^[A-Z][A-Z0-9]{1,9}\z")]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"^[A-Z][A-Za-z]{1,29}\z")]
    private static partial Regex TypePattern();

    [GeneratedRegex(@"^[a-z][a-z0-9-]{1,39}\z")]
    private static partial Regex LabelPattern();

    [GeneratedRegex(@"[%_\\]")]
    private static partial Regex LikeEscape();
}