using AgentsHub.Storage;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Import;

namespace AgentsHub.Ubt;

public sealed record RepoProjectView(string Path, string ProjectKey);

/// <summary>Which project a path belongs to: that of the repository with the longest path equal to it or its ancestor, case-insensitive, <c>/</c> and <c>\</c> alike.</summary>
public static class RepoProjects
{
    public static string? KeyFor(string path, IReadOnlyList<RepoProjectView> repos)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(repos);
        return repos.Where(r => IsSameOrUnder(path, r.Path)).MaxBy(r => Trim(r.Path).Length)?.ProjectKey;
    }

    internal static bool IsSameOrUnder(string path, string root)
    {
        var (dir, top) = (Trim(path).Replace('\\', '/'), Trim(root).Replace('\\', '/'));
        return top.Length > 0 && dir.StartsWith(top, StringComparison.OrdinalIgnoreCase) &&
               (dir.Length == top.Length || dir[top.Length] == '/' || top[^1] == '/');
    }

    private static string Trim(string path)
    {
        var t = path.Trim();
        // a root stays a root ("C:/", "/"): only a separator after a name is cut
        return t.Length > 1 && t[^1] is '/' or '\\' && t[^2] != ':' ? t[..^1] : t;
    }
}

/// <summary>The UBT module: organisations, projects, repositories, tasks, notes, labels and claims.</summary>
/// <remarks>
///     Validation failures and refused transitions throw <see cref="RefusedException" />; unknown references
///     <see cref="NotFoundException" />;
///     a stale revision <see cref="ConcurrencyConflictException" />.
/// </remarks>
public interface IUbtService
{
    Task<long> CreateOrgAsync(string name, DataClass cls, ChangeContext ctx, CancellationToken ct);

    /// <summary>The project is confirmed at once when the <c>owner</c> creates it.</summary>
    Task<ProjectView> CreateProjectAsync(long orgId, string key, string name, ChangeContext ctx, CancellationToken ct);

    /// <summary>In one transaction: the organisation named <c>p.Org</c> (created if absent; another data class is refused), the project and its repository.</summary>
    Task<ProjectView> AddProjectAsync(NewProject p, ChangeContext ctx, CancellationToken ct);

    Task<long> AddRepoAsync(string projectKey, string path, ChangeContext ctx, CancellationToken ct);

    Task<ProjectView?> ProjectForPathAsync(string cwd, CancellationToken ct);

    /// <summary>The repositories of the projects of <paramref name="orgs"/>, each with its project's key.</summary>
    Task<IReadOnlyList<RepoProjectView>> RepoProjectsAsync(IReadOnlyCollection<long> orgs, CancellationToken ct);

    Task<IReadOnlyList<ProjectView>> ProjectsAsync(CancellationToken ct);

    Task<IReadOnlyList<OrgView>> OrgsAsync(CancellationToken ct);

    /// <summary>Numbers the task from the project's counter in the same transaction; labels it <c>by-agent</c> unless the agent is <c>owner</c>.</summary>
    Task<TaskView> CreateTaskAsync(NewTask t, ChangeContext ctx, CancellationToken ct);

    Task<TaskView> GetTaskAsync(TaskRef r, CancellationToken ct);

    Task<IReadOnlyList<TaskView>> ListAsync(TaskQuery q, CancellationToken ct);

    Task<TaskPage> ListPageAsync(TaskQuery q, CancellationToken ct);

    Task<TaskView> UpdateTaskAsync(TaskRef r, TaskPatch p, long expectedRevision, ChangeContext ctx,
        CancellationToken ct);

    /// <summary>Done and dropped set the closed fields and release the claim; any other status clears them.</summary>
    Task<TaskView> SetStatusAsync(TaskRef r, ItemStatus s, long? expectedRevision, string? reason, ChangeContext ctx,
        CancellationToken ct,
        string? note = null);

    /// <summary><see cref="SetStatusAsync"/> for several tasks in one transaction: one unknown reference or refusal changes none.</summary>
    Task<IReadOnlyList<TaskView>> SetStatusManyAsync(IReadOnlyList<TaskRef> refs, ItemStatus s, string? reason,
        string? note, ChangeContext ctx,
        CancellationToken ct);

    /// <summary>
    ///     Claims for <c>ctx.Session ?? ctx.Agent</c> and sets in progress; a claim by someone else needs
    ///     <paramref name="force" />.
    /// </summary>
    Task<TaskView> ClaimAsync(TaskRef r, bool force, ChangeContext ctx, CancellationToken ct);

    /// <summary>Clears the claim and sets the task open; a claim by someone else needs <paramref name="force" />.</summary>
    Task<TaskView> ReleaseAsync(TaskRef r, bool force, ChangeContext ctx, CancellationToken ct);

    Task<IReadOnlyList<string>> ClaimersAsync(CancellationToken ct);

    /// <summary>
    /// Releases every open claim of <paramref name="claimer"/> and notes it; an in-progress task goes back to open. Returns the display ids.
    /// </summary>
    /// <remarks>
    /// With <paramref name="quietAfterSeq"/>, nothing is released if the claimer wrote after that position, nor if
    /// <paramref name="stillIdle"/>, asked inside the write, says no.
    /// </remarks>
    Task<IReadOnlyList<string>> ReleaseClaimsAsync(string claimer, string note, long? quietAfterSeq, ChangeContext ctx,
        CancellationToken ct, Func<bool>? stillIdle = null);

    Task<long> AddNoteAsync(TaskRef r, string text, ChangeContext ctx, CancellationToken ct);

    Task<IReadOnlyList<NoteView>> NotesAsync(TaskRef r, CancellationToken ct);

    /// <summary>Adds or removes a label; the label row is created on first use.</summary>
    Task SetLabelAsync(TaskRef r, string label, bool present, ChangeContext ctx, CancellationToken ct);

    /// <summary>The task's fields as of <paramref name="at" /> from its change log; null before it existed. Labels are empty.</summary>
    Task<TaskView?> TaskAsOfAsync(TaskRef r, DateTimeOffset at, CancellationToken ct);

    /// <summary>
    ///     Links <c>from &lt;type&gt; to</c> and recomputes the blocked flags it affects in the same transaction.
    ///     A live identical link returns its id and writes nothing.
    /// </summary>
    /// <exception cref="RefusedException">A self-link or a type that is not lower-kebab, 2-40 characters.</exception>
    /// <exception cref="LinkCycleException">A readiness link that would close a dependency cycle.</exception>
    Task<long> AddLinkAsync(TaskRef from, TaskRef to, string type, ChangeContext ctx, CancellationToken ct);

    /// <summary>Marks the link removed and recomputes the blocked flags it affected; removing a removed link changes nothing.</summary>
    Task RemoveLinkAsync(long linkId, ChangeContext ctx, CancellationToken ct);

    /// <summary>Recomputes every task's blocked flag from the live links; returns the number of tasks whose flag changed.</summary>
    /// <exception cref="LinkCycleException">The stored links hold a parent-child cycle.</exception>
    Task<int> RepairBlockedAsync(ChangeContext ctx, CancellationToken ct);

    /// <summary>Why the task is blocked, one line per open blocker or blocked parent; empty when it is not blocked.</summary>
    Task<IReadOnlyList<string>> ExplainBlockedAsync(TaskRef r, CancellationToken ct);

    /// <summary>
    ///     Open, unblocked, not deferred tasks of the project without the <c>needs-owner</c> label, by priority then number;
    ///     <paramref name="limit" /> is 1 to 200.
    /// </summary>
    Task<IReadOnlyList<TaskView>> ReadyAsync(string projectKey, int limit, CancellationToken ct);

    /// <summary><see cref="ReadyAsync" /> plus the count of ready tasks the limit left out.</summary>
    Task<TaskPage> ReadyPageAsync(string projectKey, int limit, CancellationToken ct);

    /// <summary>The task's live links in both directions, oldest first.</summary>
    Task<IReadOnlyList<LinkView>> LinksAsync(TaskRef r, CancellationToken ct);

    /// <summary>The live links whose From task belongs to the project, with each end's organisation (D153).</summary>
    /// <exception cref="NotFoundException">No such project.</exception>
    Task<IReadOnlyList<ProjectLink>> ProjectLinksAsync(string projectKey, CancellationToken ct);

    /// <summary>Full-text search of task text and notes, best first, one hit per task. Every term must match and is taken literally, never as FTS5 syntax.</summary>
    Task<IReadOnlyList<FindHit>> FindAsync(string query, string? projectKey, int limit, CancellationToken ct);

    Task<FindPage> FindPageAsync(string query, string? projectKey, int limit, CancellationToken ct);

    /// <summary>
    ///     The project's change-log rows after <paramref name="afterSeq" /> in commit order, at most <paramref name="limit" />
    ///     (1 to 200).
    /// </summary>
    Task<ChangeBatch> ChangesSinceAsync(string projectKey, long afterSeq, int limit, CancellationToken ct);

    /// <summary>
    ///     The project's newest change-log rows after <paramref name="afterSeq" />, newest first, at most
    ///     <paramref name="limit" />
    ///     (1 to 200), read in one transaction.
    /// </summary>
    Task<RecentChanges> RecentChangesAsync(string projectKey, long afterSeq, int limit, CancellationToken ct);

    /// <summary>
    ///     The tasks matching <paramref name="f" /> after <paramref name="after" /> in <paramref name="order" />, at most
    ///     <paramref name="limit" /> (1 to 200).
    /// </summary>
    Task<TaskSlice> QueryTasksAsync(TaskFilter f, TaskOrder order, TaskKey? after, int limit, CancellationToken ct);

    /// <summary>The counts of every list, tree, board column and the waiting counter: one function so they always agree.</summary>
    Task<TaskCounts> CountTasksAsync(TaskFilter f, CancellationToken ct);

    Task<IReadOnlyList<TaskView>> GetTasksAsync(IReadOnlyList<long> ids, CancellationToken ct);

    /// <summary>Display ids that do not parse, name no task, or name a task that did not exist at <paramref name="at"/> are left out; as of an instant, labels are empty.</summary>
    Task<IReadOnlyList<TaskView>> TasksByDisplayIdAsync(IReadOnlyList<string> displayIds, DateTimeOffset? at,
        CancellationToken ct);

    /// <summary>Keyed by the id as given; an id not spelled as the task's display id is left out (D153).</summary>
    Task<IReadOnlyDictionary<string, long>> TaskOrgsAsync(IReadOnlyList<string> displayIds, CancellationToken ct);

    /// <summary><see cref="ExplainBlockedAsync"/> for many tasks in one read; a task not blocked maps to [].</summary>
    /// <remarks>A blocker outside <paramref name="visibleOrgs"/> (null = every organisation) is named without its status.</remarks>
    Task<IReadOnlyDictionary<long, IReadOnlyList<string>>> ExplainBlockedManyAsync(IReadOnlyList<long> ids,
        IReadOnlyCollection<long>? visibleOrgs, CancellationToken ct);

    /// <summary>Newest first over the task, its notes, labels and links; <paramref name="field"/> keeps task rows that changed it.</summary>
    Task<HistoryPage> TaskHistoryAsync(TaskRef r, long? beforeSeq, int limit, string? field, AuthorKind? author,
        CancellationToken ct);

    /// <summary>The task, its labels and links as of <paramref name="at"/>; null before it existed. A linked task outside <paramref name="visibleOrgs"/> shows its display id only.</summary>
    Task<TaskVersionView?> TaskSnapshotAsync(TaskRef r, DateTimeOffset at, IReadOnlyCollection<long>? visibleOrgs,
        CancellationToken ct);

    /// <summary>
    ///     Live links, readiness types first then by id; at most <paramref name="limit" /> (1 to 100) with the total. A linked
    ///     task
    ///     outside <paramref name="visibleOrgs" /> (null = every organisation) shows its display id only.
    /// </summary>
    Task<TaskLinkPage> TaskLinksAsync(TaskRef r, int limit, IReadOnlyCollection<long>? visibleOrgs,
        CancellationToken ct);

    /// <summary>Notes oldest first after <paramref name="afterId" />, at most <paramref name="limit" /> (1 to 50).</summary>
    Task<NotePage> NotesPageAsync(TaskRef r, long afterId, int limit, CancellationToken ct);

    /// <summary>Who created and last changed each task (a readiness recompute is not a change), its versions and the agents' tokens.</summary>
    Task<IReadOnlyDictionary<long, TaskProvenance>> ProvenanceAsync(IReadOnlyList<long> taskIds, CancellationToken ct);

    /// <summary>Who created each project and when, one log read for the list; a project with no log row at all is absent.</summary>
    Task<IReadOnlyDictionary<long, ProjectCreation>> ProjectCreationsAsync(IReadOnlyList<long> projectIds,
        CancellationToken ct);

    /// <summary>
    ///     The tasks whose rows (task, note, task-label, link: both ends) lie in (<paramref name="afterSeq" />,
    ///     <paramref name="untilSeq" />],
    ///     at most <paramref name="limit" /> (1 to 200), else <c>Truncated</c>.
    /// </summary>
    Task<ChangedTaskIds> ChangedTaskIdsAsync(long afterSeq, long untilSeq, int limit, CancellationToken ct);

    /// <summary>UBT change rows of the projects (null = all), newest first, before <paramref name="beforeSeq" />, 1 to 100.</summary>
    /// <remarks>
    ///     A link row whose source task lies outside <paramref name="visibleOrgs" /> (null = every organisation) is the item
    ///     of its target, the
    ///     source named by its display id only.
    /// </remarks>
    Task<ActivityPage> ActivityAsync(IReadOnlyList<string>? projectKeys, long? beforeSeq, int limit, AuthorKind? author,
        IReadOnlyCollection<long>? visibleOrgs, CancellationToken ct);

    // every site write checks the revisions in its transaction before writing (D104)

    /// <summary>Sets the task deferred until <paramref name="until" />, in one row.</summary>
    Task<TaskView> DeferAsync(TaskRef r, DateTimeOffset until, long expectedRevision, ChangeContext ctx,
        CancellationToken ct);

    /// <summary>One transaction: the duplicate is dropped and linked <c>duplicates</c> the original. Refuses itself and an already closed duplicate.</summary>
    Task<TaskView> CloseAsDuplicateAsync(TaskRef duplicate, TaskRef original, long expectedRevision, ChangeContext ctx,
        CancellationToken ct);

    /// <summary>
    ///     One transaction: the note, needs-owner removed, status open / done / dropped (readiness recomputed). Refuses a
    ///     task without the label.
    /// </summary>
    Task<TaskView> AnswerAsync(TaskRef r, string note, AnswerOutcome outcome, long expectedRevision, ChangeContext ctx,
        CancellationToken ct);

    /// <summary>The task must be at <paramref name="expectedRevision"/>. A label, note or link write does not bump the revision.</summary>
    Task<TaskView> SetLabelAtAsync(TaskRef r, string label, bool present, long expectedRevision, ChangeContext ctx,
        CancellationToken ct);

    Task<TaskView> AddNoteAtAsync(TaskRef r, string text, long expectedRevision, ChangeContext ctx,
        CancellationToken ct);

    /// <summary>Adds the link from <paramref name="task"/> when <paramref name="outgoing"/>, else towards it; either way the revision checked is <paramref name="task"/>'s.</summary>
    Task<TaskView> AddLinkAtAsync(TaskRef task, TaskRef other, string type, bool outgoing, long expectedRevision,
        ChangeContext ctx, CancellationToken ct);

    Task<TaskView> RemoveLinkAtAsync(TaskRef task, long linkId, long expectedRevision, ChangeContext ctx,
        CancellationToken ct);

    Task<TaskView> ReleaseAtAsync(TaskRef r, long expectedRevision, ChangeContext ctx, CancellationToken ct);

    /// <summary>One transaction: a pair not at its revision throws <see cref="StaleTasksException"/>, an unknown reference <see cref="NotFoundException"/>; nothing is written.</summary>
    Task<IReadOnlyList<TaskView>> SetStatusManyAtAsync(IReadOnlyList<TaskAt> tasks, ItemStatus s, string? reason,
        ChangeContext ctx, CancellationToken ct);

    Task<IReadOnlyList<TaskView>> SetPriorityManyAtAsync(IReadOnlyList<TaskAt> tasks, Priority p, ChangeContext ctx,
        CancellationToken ct);

    Task<IReadOnlyList<TaskView>> SetLabelManyAtAsync(IReadOnlyList<TaskAt> tasks, string label, bool present,
        ChangeContext ctx, CancellationToken ct);

    /// <summary>Tasks labelled needs-owner and not closed, P0 first, then the oldest wait.</summary>
    Task<WaitingPage> WaitingAsync(TaskFilter scope, WaitingKey? after, int limit, CancellationToken ct);

    /// <summary>Confirms a project an agent created and gives it the next colour slot (D184). A confirmed one is unchanged.</summary>
    /// <exception cref="RefusedException">The caller is not the <c>owner</c>.</exception>
    /// <exception cref="NotFoundException">No such project.</exception>
    Task<ProjectView> ConfirmProjectAsync(string projectKey, ChangeContext ctx, CancellationToken ct);

    /// <summary>Gives every confirmed project without a colour slot the next one, in Id order.</summary>
    Task<int> EnsureColourSlotsAsync(ChangeContext ctx, CancellationToken ct);

    /// <summary>
    /// Imports the rows in one transaction, keeping their numbers. Any conflict writes nothing; <paramref name="dryRun"/> only reports.
    /// </summary>
    /// <exception cref="RefusedException">An invalid row, a repeated number or external id, or a readiness link type.</exception>
    Task<ImportResult> ImportAsync(string projectKey, IReadOnlyList<ImportRow> rows, bool dryRun, ChangeContext ctx,
        CancellationToken ct);

    /// <summary>Each older step is judged against the state after the newer ones are reverted.</summary>
    Task<UndoPreview> UndoPreviewAsync(UndoDirection dir, int steps, CancellationToken ct);

    /// <summary>Reverts (or puts back) <paramref name="steps"/> in one write; a conflict reverts only when confirmed.</summary>
    /// <exception cref="UndoStackChangedException">The steps are not the top of the stack now.</exception>
    /// <exception cref="StaleTasksException">A task is not at the previewed revision; nothing is written.</exception>
    /// <exception cref="RefusedException">Not a site session of the <c>owner</c>, no or too many steps, or too many tasks.</exception>
    Task<UndoResult> ApplyUndoAsync(UndoDirection dir, IReadOnlyList<UndoStepInput> steps, ChangeContext ctx,
        CancellationToken ct);
}

/// <summary>A live link <c>From &lt;Type&gt; To</c> by display ids, with the organisation of each end's task.</summary>
public sealed record ProjectLink(long Id, string From, long FromOrgId, string To, long ToOrgId, string Type);