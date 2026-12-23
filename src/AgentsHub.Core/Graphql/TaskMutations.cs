using System.Globalization;
using System.Security.Claims;
using AgentsHub.Site;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using HotChocolate;
using HotChocolate.Types;
using HotChocolate.Types.Relay;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The site's task writes (D104): each names the revision it was made against; a stale one answers CONFLICT and writes
///     nothing. Provenance is the owner over the sign-in session.
/// </summary>
[ExtendObjectType(OperationTypeNames.Mutation)]
public sealed class TaskMutations
{
    /// <summary>Creates a task; a resent <paramref name="key" /> of this session returns the first one and creates nothing.</summary>
    public async Task<TaskNode> CreateTaskAsync(CreateTaskInput input, string key, [Service] IUbtService ubt,
        [Service] ISiteChangeContext site, ClaimsPrincipal user,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(ubt);
        var task = new NewTask(input.Project, input.Title, input.Type ?? "Task", input.Priority ?? Priority.P2,
            input.Size, input.Description, input.Labels,
            Acceptance: input.Acceptance);
        return new TaskNode(await ubt.CreateTaskAsync(task, Keyed(site, user, $"createTask:{key}"), ct)
            .ConfigureAwait(false));
    }

    public async Task<TaskNode> UpdateTaskAsync([ID("Task")] long id, long revision, TaskPatchInput patch,
        [Service] IUbtService ubt,
        [Service] ISiteChangeContext site, ClaimsPrincipal user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(ubt);
        return new TaskNode(await ubt.UpdateTaskAsync(Ref(id), patch.ToPatch(), revision, Ctx(site, user), ct)
            .ConfigureAwait(false));
    }

    /// <summary>BLOCKED is refused (it comes from links); DEFERRED needs <paramref name="deferUntil" />.</summary>
    public async Task<TaskNode> SetTaskStatusAsync([ID("Task")] long id, long revision, SiteTaskStatus status,
        [Service] IUbtService ubt,
        [Service] ISiteChangeContext site, ClaimsPrincipal user, CancellationToken ct, string? reason = null,
        DateTimeOffset? deferUntil = null)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        var stored = SiteStatuses.Stored(status);
        if (stored == ItemStatus.Deferred)
            return new TaskNode(await ubt
                .DeferAsync(Ref(id), deferUntil ?? throw new RefusedException("Deferred needs a date"), revision,
                    Ctx(site, user), ct)
                .ConfigureAwait(false));
        return new TaskNode(await ubt.SetStatusAsync(Ref(id), stored, revision, reason, Ctx(site, user), ct)
            .ConfigureAwait(false));
    }

    public async Task<TaskNode> SetTaskLabelAsync([ID("Task")] long id, long revision, string label, bool present,
        [Service] IUbtService ubt,
        [Service] ISiteChangeContext site, ClaimsPrincipal user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        return new TaskNode(await ubt.SetLabelAtAsync(Ref(id), label, present, revision, Ctx(site, user), ct)
            .ConfigureAwait(false));
    }

    /// <summary>Adds a note; a resent <paramref name="key" /> of this session adds nothing.</summary>
    public async Task<TaskNode> AddTaskNoteAsync([ID("Task")] long id, long revision, string text, string key,
        [Service] IUbtService ubt,
        [Service] ISiteChangeContext site, ClaimsPrincipal user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        return new TaskNode(await ubt.AddNoteAtAsync(Ref(id), text, revision,
                Keyed(site, user, $"addTaskNote:{id.ToString(CultureInfo.InvariantCulture)}:{key}"), ct)
            .ConfigureAwait(false));
    }

    /// <summary>
    ///     Links this task <c>&lt;type&gt;</c> <paramref name="other" /> (a display id), or <paramref name="other" /> to this
    ///     task when not
    ///     <paramref name="outgoing" />; the revision is this task's either way.
    /// </summary>
    public async Task<TaskNode> AddTaskLinkAsync([ID("Task")] long id, long revision, string other, string type,
        [Service] IUbtService ubt,
        [Service] ISiteChangeContext site, ClaimsPrincipal user, CancellationToken ct, bool outgoing = true)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        return new TaskNode(await ubt
            .AddLinkAtAsync(Ref(id), TaskRef.Parse(other), type, outgoing, revision, Ctx(site, user), ct)
            .ConfigureAwait(false));
    }

    public async Task<TaskNode> RemoveTaskLinkAsync([ID("Task")] long id, long revision, long linkId,
        [Service] IUbtService ubt,
        [Service] ISiteChangeContext site, ClaimsPrincipal user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        return new TaskNode(await ubt.RemoveLinkAtAsync(Ref(id), linkId, revision, Ctx(site, user), ct)
            .ConfigureAwait(false));
    }

    /// <summary>Drops this task as a duplicate of <paramref name="original" /> (a display id) and links them.</summary>
    public async Task<TaskNode> CloseAsDuplicateAsync([ID("Task")] long id, long revision, string original,
        [Service] IUbtService ubt,
        [Service] ISiteChangeContext site, ClaimsPrincipal user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        return new TaskNode(await ubt
            .CloseAsDuplicateAsync(Ref(id), TaskRef.Parse(original), revision, Ctx(site, user), ct)
            .ConfigureAwait(false));
    }

    /// <summary>Answers "Waiting for you": the note, needs-owner removed, the outcome's status.</summary>
    public async Task<TaskNode> AnswerWaitingAsync([ID("Task")] long id, long revision, string note,
        AnswerOutcome outcome, [Service] IUbtService ubt,
        [Service] ISiteChangeContext site, ClaimsPrincipal user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        return new TaskNode(await ubt.AnswerAsync(Ref(id), note, outcome, revision, Ctx(site, user), ct)
            .ConfigureAwait(false));
    }

    /// <summary>The owner releases an agent's claim.</summary>
    public async Task<TaskNode> ReleaseTaskAsync([ID("Task")] long id, long revision, [Service] IUbtService ubt,
        [Service] ISiteChangeContext site, ClaimsPrincipal user,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        return new TaskNode(await ubt.ReleaseAtAsync(Ref(id), revision, Ctx(site, user), ct).ConfigureAwait(false));
    }

    /// <summary>Any stale pair: CONFLICT naming every stale task, nothing written. BLOCKED and DEFERRED are refused.</summary>
    public async Task<IReadOnlyList<TaskNode>> SetTasksStatusAsync(IReadOnlyList<TaskAtInput> tasks,
        SiteTaskStatus status, [Service] IUbtService ubt,
        [Service] ISiteChangeContext site, ClaimsPrincipal user, CancellationToken ct, string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        var stored = SiteStatuses.Stored(status);
        if (stored == ItemStatus.Deferred)
            throw new RefusedException("Defer tasks one at a time: each needs a date");
        return Nodes(await ubt.SetStatusManyAtAsync(Pairs(tasks), stored, reason, Ctx(site, user), ct)
            .ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<TaskNode>> SetTasksPriorityAsync(IReadOnlyList<TaskAtInput> tasks,
        Priority priority, [Service] IUbtService ubt,
        [Service] ISiteChangeContext site, ClaimsPrincipal user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        return Nodes(
            await ubt.SetPriorityManyAtAsync(Pairs(tasks), priority, Ctx(site, user), ct).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<TaskNode>> SetTasksLabelAsync(IReadOnlyList<TaskAtInput> tasks, string label,
        bool present, [Service] IUbtService ubt,
        [Service] ISiteChangeContext site, ClaimsPrincipal user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        return Nodes(await ubt.SetLabelManyAtAsync(Pairs(tasks), label, present, Ctx(site, user), ct)
            .ConfigureAwait(false));
    }

    private static TaskRef Ref(long id)
    {
        return TaskRef.Parse("#" + id.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    ///     The site's context of a signed-in write: refused when the cookie carries no sign-in session (it would write as
    ///     <c>site:signin</c>, one session and key space for every such cookie); the client signs in again.
    /// </summary>
    internal static ChangeContext Ctx(ISiteChangeContext site, ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(user);
        if (SiteHosting.Session(user) is null)
            throw new RefusedException("Sign in again: this sign-in has no session.");
        return site.Current;
    }

    /// <summary>
    ///     The site's context with the idempotency key
    ///     <c>&lt;session&gt;:&lt;operation&gt;[:&lt;task row id&gt;]:&lt;key&gt;</c>
    ///     (<paramref name="scoped" />): a retried press never writes twice, and a key reused on another operation or task is
    ///     another write.
    /// </summary>
    internal static ChangeContext Keyed(ISiteChangeContext site, ClaimsPrincipal user, string scoped)
    {
        if (scoped.EndsWith(':', StringComparison.Ordinal) || scoped.Split(':')[^1].Trim().Length == 0)
            throw new RefusedException("a key is required");
        var ctx = Ctx(site, user);
        return ctx with { IdempotencyKey = $"{ctx.Session}:{scoped}" };
    }

    /// <remarks>
    ///     An empty list passes through: the service refuses it, and more than <see cref="UbtService.MaxBulk" /> pairs
    ///     (the one cap).
    /// </remarks>
    private static IReadOnlyList<TaskAt> Pairs(IReadOnlyList<TaskAtInput> tasks)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        return [.. tasks.Select(t => new TaskAt(Ref(t.Id), t.Revision))];
    }

    private static IReadOnlyList<TaskNode> Nodes(IReadOnlyList<TaskView> views)
    {
        return [.. views.Select(v => new TaskNode(v))];
    }
}

[ExtendObjectType(OperationTypeNames.Query)]
public sealed class TaskLimitQueries
{
    /// <summary>The bulk bar's cap (<see cref="UbtService.MaxBulk" />).</summary>
    public TaskLimits TaskLimits => new(UbtService.MaxBulk);
}
