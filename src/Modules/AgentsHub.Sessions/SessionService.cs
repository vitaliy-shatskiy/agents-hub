using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Contracts;
using AgentsHub.Memory;
using AgentsHub.Sessions.Domain;
using AgentsHub.Sessions.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Sessions;

/// <summary>The session registry over the hub store; reads tasks only through IUbtService.</summary>
public sealed partial class SessionService : ISessionService
{
    private const int FeedLimit = 200;
    private const int ChangedLimit = 20;
    private const int ReadyLimit = 5;

    /// <summary>The rest of a request's worktrees is ignored: each costs a read and the capsule shows few.</summary>
    private const int WorktreeLimit = 20;

    private const int ListLimit = 200;
    private const int SessionPrefix = 8;
    private const string NeedsOwnerLabel = "needs-owner";

    private const int StandingLimit = 20;

    /// <summary>How long a placeholder resolves after its replay (D59).</summary>
    public static readonly TimeSpan PlaceholderLifetime = TimeSpan.FromDays(7);

    private static readonly string TaskEntity = EntityName<TaskItem>();
    private static readonly string NoteEntity = EntityName<TaskNote>();
    private static readonly string LinkEntity = EntityName<Link>();
    private static readonly string StatusField = Camel(nameof(TaskItem.Status));
    private static readonly string BlockedField = Camel(nameof(TaskItem.IsBlocked));
    private static readonly string UpdatedField = Camel(nameof(TaskItem.UpdatedAt));

    /// <summary>
    /// How long a claiming session may show no activity (change-log row or hook call) before its claims are released.
    /// Never counted from before the hub began to watch.
    /// </summary>
    public static readonly TimeSpan ClaimIdle = TimeSpan.FromHours(24);

    private static readonly ItemStatus[] OpenStatuses =
        [ItemStatus.Open, ItemStatus.InProgress, ItemStatus.Waiting, ItemStatus.Deferred, ItemStatus.Watch];

    private readonly SessionActivity? _activity;
    private readonly IMemoryService? _memory;
    private readonly HubReader _reader;
    private readonly StaleReasonScope? _reasons;
    private readonly TimeProvider _time;
    private readonly IUbtService _ubt;

    private readonly HubWriter _writer;

    /// <param name="time">The clock of the capsule's generated instant.</param>
    /// <param name="memory">The fact store; without it the changed section holds task changes only.</param>
    /// <param name="activity">The hook calls this hub process saw; without it the change log alone tells
    ///     activity.</param>
    /// <param name="reasons">Redaction of a stale fact's reason; without it no reason is shown (fails closed).</param>
    public SessionService(HubWriter writer, HubReader reader, IUbtService ubt, TimeProvider time,
        IMemoryService? memory = null,
        SessionActivity? activity = null, StaleReasonScope? reasons = null)
    {
        _reasons = reasons;
        _activity = activity;
        _writer = writer;
        _reader = reader;
        _ubt = ubt;
        _time = time;
        _memory = memory;
        writer.Register<SessionsDbContext>(o => new SessionsDbContext(o));
    }

    public async Task<CapsuleResult> StartAsync(CapsuleRequest r, ChangeContext ctx, CancellationToken ct)
    {
        var key = Required(r.SessionKey, "session key");
        var cwd = Required(r.Cwd, "cwd");
        var (project, data) = await GatherAsync(r, key, ct).ConfigureAwait(false);
        // after a compaction or resume the context lost the goal: it goes back beside the capsule, within the same cap
        var goal = _memory is not null && GoalPin.Reprints(r.Source)
            ? await _memory.SessionGoalAsync(key, ct).ConfigureAwait(false)
            : null;
        // the hook caches this capsule and may print it later behind a stale line
        var capsule = CapsuleBuilder.Build(data,
                CapsuleBuilder.Budget - CapsuleBuilder.StaleReserve -
                (goal is null ? 0 : GoalPin.Line(goal).Length + 1))
            with
        {
            Goal = goal
        };
        await WriteAsync(ctx, async (db, now, c) =>
        {
            var session = await db.Sessions.SingleOrDefaultAsync(s => s.SessionKey == key, c).ConfigureAwait(false);
            if (session is null)
            {
                session = new Session { SessionKey = key, StartedAt = now };
                db.Sessions.Add(session);
            }

            session.Cwd = cwd;
            session.ProjectId = project?.Id;
            session.Account = ctx.Account ?? session.Account;
            session.Model = ctx.Model ?? session.Model;
            session.Agent = ctx.Agent ?? session.Agent;
            session.LastSeenAt = now;
            session.EndedAt = null;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 0;
        }, ct).ConfigureAwait(false);
        return capsule;
    }

    public async Task AckCapsuleAsync(string cwd, long lastSeq, ChangeContext ctx, CancellationToken ct)
    {
        var project = string.IsNullOrWhiteSpace(cwd)
            ? null
            : await _ubt.ProjectForPathAsync(cwd.Trim(), ct).ConfigureAwait(false);
        if (project is not null)
            await MoveMarkAsync(project, lastSeq, ctx, ct).ConfigureAwait(false);
    }

    public async Task MarkSeenAsync(string projectKey, long lastSeq, ChangeContext ctx, CancellationToken ct)
    {
        var key = Required(projectKey, "project key");
        var project =
            (await _ubt.ProjectsAsync(ct).ConfigureAwait(false)).FirstOrDefault(p =>
                string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase))
            ?? throw NotFoundException.Of($"project {key}");
        await MoveMarkAsync(project, lastSeq, ctx, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> HeartbeatAsync(string sessionKey, ChangeContext ctx, CancellationToken ct)
    {
        var key = Required(sessionKey, "session key");
        var unacked = await UnackedAsync(key, ct).ConfigureAwait(false);
        var ids = unacked.Select(x => x.Id).ToList();
        await WriteAsync(ctx, async (db, now, c) =>
        {
            var session = await SessionAsync(db, key, c).ConfigureAwait(false);
            session.LastSeenAt = now;
            session.EndedAt = null;
            // a mapping recorded meanwhile waits for the next heartbeat
            foreach (var p in await db.Placeholders.Where(p => ids.Contains(p.Id)).ToListAsync(c).ConfigureAwait(false))
                p.AckedAt = now;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 0;
        }, ct).ConfigureAwait(false);
        return [.. unacked.Select(x => $"{x.Line.Placeholder} -> {x.Line.Id}")];
    }

    public async Task EndAsync(string sessionKey, ChangeContext ctx, CancellationToken ct)
    {
        var key = Required(sessionKey, "session key");
        await WriteAsync(ctx, async (db, now, c) =>
        {
            // a session whose start never reached the hub has nothing to end: not refused
            if (await db.Sessions.SingleOrDefaultAsync(s => s.SessionKey == key, c).ConfigureAwait(false) is not
                { } session)
                return 0;
            session.EndedAt = now;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 0;
        }, ct).ConfigureAwait(false);
        // claims end with the session, registered or not; a key that is no session id (an agent name) releases nothing
        if (IsSessionId(key))
            await _ubt.ReleaseClaimsAsync(key, $"claim released: session {key} ended", null, ctx, ct)
                .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> ReleaseIdleClaimsAsync(ChangeContext ctx, CancellationToken ct)
    {
        var claimers = await _ubt.ClaimersAsync(ct).ConfigureAwait(false);
        if (claimers.Count == 0)
            return [];
        // one snapshot; the release re-checks the log position inside the writer
        var (last, horizon) = await _reader
            .ReadAsync<SessionsDbContext, (IReadOnlyDictionary<string, DateTimeOffset>, long)>(async (db, c) =>
            {
                var connection = (SqliteConnection)db.Database.GetDbConnection();
                return (await ChangeLogReader.LastWritesAsync(connection, claimers, c).ConfigureAwait(false),
                    await ChangeLogReader.NewestSeqAsync(connection, c).ConfigureAwait(false));
            }, ct).ConfigureAwait(false);
        var before = _time.GetUtcNow() - ClaimIdle;
        // hub downtime and machine sleep are no idle time
        var watching = _activity?.Watch();

        bool Idle(string session, DateTimeOffset wrote)
        {
            return Max(Max(wrote, _activity?.LastSeen(session)), watching) < before;
        }

        var released = new List<string>();
        // a claimer that never wrote as a session is an agent name: never released by age
        foreach (var (session, wrote) in last.Where(x => IsSessionId(x.Key) && Idle(x.Key, x.Value)))
            released.AddRange(await _ubt.ReleaseClaimsAsync(session, $"claim released: session {session} idle 24 h",
                horizon, ctx, ct,
                () => Idle(session, wrote)).ConfigureAwait(false));
        return released;
    }

    public async Task<CapsuleResult> PeekAsync(CapsuleRequest r, CancellationToken ct)
    {
        Required(r.Cwd, "cwd");
        var key = string.IsNullOrWhiteSpace(r.SessionKey) ? null : r.SessionKey;
        return CapsuleBuilder.Build((await GatherAsync(r, key, ct).ConfigureAwait(false)).Data);
    }

    public Task MapPlaceholderAsync(string placeholder, long taskId, string? sessionKey, ChangeContext ctx,
        CancellationToken ct)
    {
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var existing = await db.Placeholders.SingleOrDefaultAsync(p => p.Placeholder == placeholder, c)
                .ConfigureAwait(false);
            if (existing is not null)
                return existing.TaskId == taskId
                    ? 0
                    : throw new RefusedException($"placeholder {placeholder} already names another task");
            db.Placeholders.Add(new PlaceholderMap
            { Placeholder = placeholder, TaskId = taskId, SessionKey = sessionKey, CreatedAt = now });
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 0;
        }, ct);
    }

    public Task<long?> ResolvePlaceholderAsync(string placeholder, CancellationToken ct)
    {
        var since = _time.GetUtcNow() - PlaceholderLifetime;
        return _reader.ReadAsync<SessionsDbContext, long?>((db, c) =>
            db.Placeholders.Where(p => p.Placeholder == placeholder && p.CreatedAt >= since)
                .Select(p => (long?)p.TaskId).SingleOrDefaultAsync(c), ct);
    }

    public async Task WarmUpAsync(CancellationToken ct)
    {
        const string nobody = "warm-up";
        var request = new CapsuleRequest(nobody, Path.Combine(AppContext.BaseDirectory, nobody), []);
        CapsuleBuilder.Build((await GatherAsync(request, nobody, ct).ConfigureAwait(false)).Data);
        await _reader
            .ReadAsync<SessionsDbContext, Session?>(
                (db, c) => db.Sessions.SingleOrDefaultAsync(s => s.SessionKey == nobody, c), ct)
            .ConfigureAwait(false);
        await UnackedAsync(nobody, ct).ConfigureAwait(false);
        await ResolvePlaceholderAsync(nobody, ct).ConfigureAwait(false);
        if (await _ubt.ProjectsAsync(ct).ConfigureAwait(false) is [var project, ..])
            CapsuleBuilder.Build(await GatherAsync(project, request, nobody, _time.GetUtcNow(), ct)
                .ConfigureAwait(false));
        // the writer rolls back when its work throws: the only way to run the insert without keeping it
        try
        {
            await WriteAsync<int>(ChangeContext.Hub, async (db, now, c) =>
            {
                await db.Sessions.SingleOrDefaultAsync(s => s.SessionKey == nobody, c).ConfigureAwait(false);
                await db.CapsuleMarks.SingleOrDefaultAsync(m => m.ProjectId == 0, c).ConfigureAwait(false);
                db.Sessions.Add(new Session
                {
                    SessionKey = nobody, Cwd = request.Cwd, Agent = ChangeContext.Hub.Agent, StartedAt = now,
                    LastSeenAt = now
                });
                await db.SaveChangesAsync(c).ConfigureAwait(false);
                throw new WarmUpRollbackException();
            }, ct).ConfigureAwait(false);
        }
        catch (WarmUpRollbackException)
        {
        }
    }

    private async Task MoveMarkAsync(ProjectView project, long lastSeq, ChangeContext ctx, CancellationToken ct)
    {
        // the caller is untrusted: a position past the newest change would hide changes not made yet
        var newest = (await _ubt.RecentChangesAsync(project.Key, 0, 1, ct).ConfigureAwait(false)).LastSeq;
        if (_memory is not null && lastSeq > newest)
            newest = Math.Max(newest, await _memory.NewestFactSeqAsync(project.Id, newest, ct).ConfigureAwait(false));
        var seen = Math.Min(lastSeq, newest);
        if (seen <= 0)
            return;
        await WriteAsync(ctx, async (db, _, c) =>
        {
            // an older capsule's ack or a concurrent writer never moves the mark back
            var mark = await db.CapsuleMarks.SingleOrDefaultAsync(m => m.ProjectId == project.Id, c)
                .ConfigureAwait(false);
            if (mark is null)
                db.CapsuleMarks.Add(new CapsuleMark { ProjectId = project.Id, LastSeenSeq = seen });
            else if (seen > mark.LastSeenSeq)
                mark.LastSeenSeq = seen;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 0;
        }, ct).ConfigureAwait(false);
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset? b)
    {
        return b is { } x && x > a ? x : a;
    }

    /// <summary>
    ///     The shape of a Claude Code session id, the only claimer a session end or the idle job releases.
    /// </summary>
    private static bool IsSessionId(string key)
    {
        return Guid.TryParseExact(key, "D", out _);
    }

    /// <summary>
    /// Each IUbtService call is its own read transaction: the sections after changed may be newer than LastSeq,
    /// never older.
    /// </summary>
    private async Task<(ProjectView? Project, CapsuleData Data)> GatherAsync(CapsuleRequest r, string? key,
        CancellationToken ct)
    {
        var project = await _ubt.ProjectForPathAsync(r.ProjectDirectory, ct).ConfigureAwait(false);
        var generated = _time.GetUtcNow();
        if (project is null)
        {
            var anywhere = await MineAsync(null, key, ct).ConfigureAwait(false);
            var (personal, unread) = await StandingAsync(null, ct).ConfigureAwait(false);
            return (null, new CapsuleData(null, null, generated, [], anywhere, [], [], [], 0,
                    $"aghub project add --key <KEY> --name <name> --path {r.ProjectDirectory.Trim()}")
            { Standing = personal, StandingUnread = unread });
        }

        return (project, await GatherAsync(project, r, key, generated, ct).ConfigureAwait(false));
    }

    private async Task<CapsuleData> GatherAsync(ProjectView project, CapsuleRequest r, string? key,
        DateTimeOffset generated, CancellationToken ct)
    {
        var (mark, since, horizon) = await MarkAsync(project.Id, ct).ConfigureAwait(false);
        // after a burst the latest changes show, and the mark passes the older ones reported as left out
        var feed = await _ubt.RecentChangesAsync(project.Key, mark, FeedLimit, ct).ConfigureAwait(false);
        var hidden = await NeedsOwnerAsync(project.Key, ct).ConfigureAwait(false);
        // separate read transactions stop at one horizon, so the mark never passes a row one read missed
        var taskRows = feed.Rows.Where(x => x.Seq <= horizon).ToList();
        var taskBelow = taskRows.Count > 0 ? taskRows.Max(x => x.Seq) : mark;
        var taskLast = feed.LastSeq <= horizon ? feed.LastSeq : taskBelow;
        var (taskLines, taskCut) = await ChangedAsync(taskRows, hidden, ct).ConfigureAwait(false);
        // one global Seq: fact changes merge newest first under the same cap
        var facts = _memory is null
            ? new FactChangePage([], false)
            : await _memory.ChangesPageForProjectAsync(project.Id, mark, horizon, ChangedLimit, ct)
                .ConfigureAwait(false);
        var said = await FactSaidAsync(project.Id, facts.Changes, ct).ConfigureAwait(false);
        var merged = taskLines
            .Concat(facts.Changes.Select(f => (f.Seq, Line: new ChangedLine(f.DisplayId, said(f), f.By))))
            .OrderByDescending(x => x.Seq).ToList();
        var changed = merged.Take(ChangedLimit).Select(x => x.Line).ToList();
        var cut = taskCut || facts.More || merged.Count > ChangedLimit;
        var lastSeq = facts.Changes.Count == 0 ? taskLast : Math.Max(taskLast, facts.Changes.Max(f => f.Seq));
        var mine = await MineAsync(project.Key, key, ct).ConfigureAwait(false);
        var ready = (await _ubt.ReadyAsync(project.Key, ReadyLimit, ct).ConfigureAwait(false))
            .Select(t => new ReadyLine(t.DisplayId, t.Priority.ToString(), t.Size?.ToString(), t.Title)).ToList();
        var worktrees = await WorktreesAsync(project.Key, [.. (r.Worktrees ?? []).Take(WorktreeLimit)], ct)
            .ConfigureAwait(false);
        var unacked = key is null
            ? []
            : (await UnackedAsync(key, ct).ConfigureAwait(false)).Select(x => x.Line).ToList();
        var (standing, unread) = await StandingAsync(project.Id, ct).ConfigureAwait(false);
        return new CapsuleData(project.Key, since, generated, changed, mine, ready, worktrees, unacked, lastSeq, null,
            feed.OlderLeftOut || cut)
        { Standing = standing, StandingUnread = unread };
    }

    /// <summary>
    ///     Outside a project only personal organisations' facts, so a work fact never enters such a session.
    /// </summary>
    private async Task<(IReadOnlyList<StandingLine> Facts, int Unread)> StandingAsync(long? projectId,
        CancellationToken ct)
    {
        if (_memory is null)
            return ([], 0);
        var page = await _memory.StandingFactsAsync(OrgScope.ForProject(projectId), StandingLimit, ct)
            .ConfigureAwait(false);
        return ([.. page.Facts.Select(f => new StandingLine(f.DisplayId, f.Text, f.IsStale))], page.More);
    }

    /// <summary>Redacts a stale reason for the project's scope before it is cut: the cut may split a path.</summary>
    private async Task<Func<FactChange, string>> FactSaidAsync(long projectId, IReadOnlyList<FactChange> changes,
        CancellationToken ct)
    {
        if (_reasons is null || !changes.Any(c => c.StaleReason is not null))
            return c => c.What;
        var redact = await _reasons(projectId, ct).ConfigureAwait(false);
        return c => c.Said(redact);
    }

    /// <summary>Horizon is the log's newest position, shared by the capsule's reads.</summary>
    private Task<(long Mark, DateTimeOffset? Since, long Horizon)> MarkAsync(long projectId, CancellationToken ct)
    {
        return _reader.ReadAsync<SessionsDbContext, (long, DateTimeOffset?, long)>(async (db, c) =>
        {
            var connection = (SqliteConnection)db.Database.GetDbConnection();
            var horizon = await ChangeLogReader.NewestSeqAsync(connection, c).ConfigureAwait(false);
            var mark = await db.CapsuleMarks.Where(m => m.ProjectId == projectId).Select(m => m.LastSeenSeq)
                .SingleOrDefaultAsync(c).ConfigureAwait(false);
            if (mark == 0)
                return (0, null, horizon);
            var at = await ChangeLogReader.SinceAsync(connection, null, mark - 1, 1, c).ConfigureAwait(false);
            return (mark, at.Count > 0 ? at[0].At : null, horizon);
        }, ct);
    }

    /// <summary>Ids of tasks labelled needs-owner: never in an agent's capsule (D82).</summary>
    private async Task<HashSet<long>> NeedsOwnerAsync(string projectKey, CancellationToken ct)
    {
        var ids = new HashSet<long>();
        for (var after = 0L; ;)
        {
            var page = await _ubt.ListAsync(new TaskQuery(projectKey, null, NeedsOwnerLabel, ListLimit, after), ct)
                .ConfigureAwait(false);
            ids.UnionWith(page.Select(t => t.Id));
            if (page.Count < ListLimit)
                return ids;
            after = Number(page[^1].DisplayId);
        }
    }

    // this session's open claims first (every project, this one first), then the project's other in-progress tasks
    private async Task<IReadOnlyList<MineLine>> MineAsync(string? projectKey, string? key, CancellationToken ct)
    {
        var own = key is null
            ? []
            : (await _ubt.ListAsync(new TaskQuery(null, OpenStatuses, null, ListLimit, ClaimedBy: key), ct)
                .ConfigureAwait(false))
            .OrderBy(t => Is(t.ProjectKey, projectKey) ? 0 : 1).ToList();
        var others = projectKey is null
            ? []
            : (await _ubt.ListAsync(new TaskQuery(projectKey, [ItemStatus.InProgress], null, ListLimit), ct)
                .ConfigureAwait(false))
            .Where(t => key is null || !Is(t.ClaimedBy, key)).ToList();
        var tasks = own.Concat(others).Where(t => !t.Labels.Contains(NeedsOwnerLabel, StringComparer.Ordinal)).ToList();
        var claimers = tasks.Select(t => t.ClaimedBy).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var sessions = claimers.Count == 0
            ? []
            : await _reader.ReadAsync<SessionsDbContext, HashSet<string>>(async (db, c) =>
                [
                    .. await db.Sessions.Where(s => claimers.Contains(s.SessionKey)).Select(s => s.SessionKey)
                        .ToListAsync(c).ConfigureAwait(false)
                ],
                ct).ConfigureAwait(false);
        if (key is not null)
            sessions.Add(key);
        return
        [
            .. tasks.Select(t => new MineLine(t.DisplayId, t.DisplayStatus,
                t.ClaimedBy is { } who && sessions.Contains(who) ? By(who, null) : t.ClaimedBy, t.Title))
        ];
    }

    private async Task<IReadOnlyList<WorktreeLine>> WorktreesAsync(string projectKey,
        IReadOnlyList<WorktreeInfo> worktrees, CancellationToken ct)
    {
        var lines = new List<WorktreeLine>(worktrees.Count);
        foreach (var w in worktrees)
        {
            string? task = null;
            foreach (Match m in Digits().Matches(w.Branch ?? ""))
            {
                if (!long.TryParse(m.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n == 0)
                    continue;
                // the first task numbered above n - 1 is task n when it exists
                var next = await _ubt.ListAsync(new TaskQuery(projectKey, null, null, 1, n - 1), ct)
                    .ConfigureAwait(false);
                if (next.Count == 1 && Number(next[0].DisplayId) == n)
                {
                    task = next[0].DisplayId;
                    break;
                }
            }

            lines.Add(new WorktreeLine(w.Path, w.Branch ?? "", task));
        }

        return lines;
    }

    private async Task<IReadOnlyList<(long Id, IdLine Line)>> UnackedAsync(string key, CancellationToken ct)
    {
        var maps = await _reader.ReadAsync<SessionsDbContext, List<PlaceholderMap>>((db, c) =>
                db.Placeholders.Where(p => p.SessionKey == key && p.AckedAt == null).OrderBy(p => p.Id).ToListAsync(c),
            ct)
            .ConfigureAwait(false);
        var display = new Dictionary<long, string>();
        var lines = new List<(long, IdLine)>(maps.Count);
        foreach (var p in maps)
            lines.Add((p.Id,
                new IdLine(p.Placeholder, await DisplayIdAsync(p.TaskId, display, ct).ConfigureAwait(false))));
        return lines;
    }

    private Task<T> WriteAsync<T>(ChangeContext ctx,
        Func<SessionsDbContext, DateTimeOffset, CancellationToken, Task<T>> work, CancellationToken ct)
    {
        return _writer.WriteAsync(ctx, (s, c) => work(s.Db<SessionsDbContext>(), s.Now, c), ct);
    }

    private static async Task<Session> SessionAsync(SessionsDbContext db, string key, CancellationToken ct)
    {
        return await db.Sessions.SingleOrDefaultAsync(s => s.SessionKey == key, ct).ConfigureAwait(false)
               ?? throw NotFoundException.Of($"session {key}");
    }

    private static string? By(string? session, string? agent)
    {
        return session is null ? agent : "s:" + session[..Math.Min(SessionPrefix, session.Length)];
    }

    private static long Number(string displayId)
    {
        return long.Parse(displayId.AsSpan(displayId.LastIndexOf('-', StringComparison.Ordinal) + 1), CultureInfo.InvariantCulture);
    }

    private static string TaskRefText(long taskId)
    {
        return string.Create(CultureInfo.InvariantCulture, $"#{taskId}");
    }

    private static string Required(string? value, string what)
    {
        return string.IsNullOrWhiteSpace(value) ? throw new RefusedException($"{what} is required") : value.Trim();
    }

    private static string Camel(string name)
    {
        return JsonNamingPolicy.CamelCase.ConvertName(name);
    }

    private static string EntityName<T>()
    {
        return typeof(T).GetCustomAttribute<LogEntityAttribute>()!.Name;
    }

    [GeneratedRegex("[0-9]+", RegexOptions.NonBacktracking)]
    private static partial Regex Digits();
}
