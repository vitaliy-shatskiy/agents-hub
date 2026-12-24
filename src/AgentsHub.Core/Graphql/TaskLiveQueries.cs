using AgentsHub.Storage;
using AgentsHub.Ubt;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>"Waiting for you" and the live merge's read.</summary>
[ExtendObjectType(OperationTypeNames.Query)]
public sealed class TaskLiveQueries
{
    public const int MaxWaiting = 50, MaxChanged = 200;

    /// <summary>Tasks labelled needs-owner, not done or dropped, in the scope; P0 first, then the oldest; 50 per page.</summary>
    public async Task<WaitingConnection> GetWaitingForMeAsync([Service] IUbtService ubt, IResolverContext context,
        CancellationToken ct,
        IReadOnlyList<string>? projects = null, SiteOrgScope org = SiteOrgScope.All, int? first = MaxWaiting,
        string? after = null)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        var key = after is null ? null : TaskCursor.Decode<WaitingKey>(TaskCursor.Waiting, after);
        var page = await ubt.WaitingAsync(new TaskFilter(projects, TaskFilterInput.Scope(org)), key,
                TaskCursor.Take(first, MaxWaiting, MaxWaiting), ct)
            .ConfigureAwait(false);
        var scope = await TaskScopes.Of(context).ListScopeAsync(projects, org, ct).ConfigureAwait(false);
        var edges = page.Items.Select(i => new WaitingEdge(
            TaskCursor.Encode(TaskCursor.Waiting, new WaitingKey(i.Task.Priority, i.Since, i.Task.Id)),
            new SiteWaitingItem(new TaskNode(i.Task, scope), i.Since, i.AskedBy, i.Question, i.ContextNote))).ToList();
        return new WaitingConnection(edges, PageInfo.Forward(edges, e => e.Cursor, page.HasMore), page.Total);
    }

    /// <summary>
    ///     The tasks whose rows lie in (<paramref name="afterSeq" />, <paramref name="untilSeq" />], at most 200 (else
    ///     truncated: refetch),
    ///     each with whether it still matches <paramref name="filter" />; only tasks of the organisations the list's rows can
    ///     come from.
    /// </summary>
    public async Task<ChangedTasks> GetChangedTasksAsync(long afterSeq, long untilSeq, TaskFilterInput filter,
        [Service] IUbtService ubt,
        IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(ubt);
        if (untilSeq < afterSeq)
            throw new RefusedException($"untilSeq {untilSeq} is before afterSeq {afterSeq}");
        var changed = await ubt.ChangedTaskIdsAsync(afterSeq, untilSeq, MaxChanged, ct).ConfigureAwait(false);
        if (changed.Ids.Count == 0)
            return new ChangedTasks([], changed.UntilSeq, changed.Truncated);
        var tasks = await ubt.GetTasksAsync(changed.Ids, ct).ConfigureAwait(false);
        var matching =
            (await ubt.QueryTasksAsync(filter.ToFilter() with { Ids = changed.Ids }, TaskOrder.UpdatedDesc, null,
                MaxChanged, ct).ConfigureAwait(false))
            .Tasks.Select(t => t.Id).ToHashSet();
        var scopes = TaskScopes.Of(context);
        var scope = await scopes.ListScopeAsync(filter.Projects, filter.Org, ct).ConfigureAwait(false);
        // a task of an organisation the list's rows cannot come from never matches: it is left out, not shown
        var rows = await scopes.RowOrgsAsync(filter.Projects, filter.Org, ct).ConfigureAwait(false);
        var projects =
            (await scopes.ProjectsAsync(ct).ConfigureAwait(false)).ToDictionary(p => p.Key, p => p.OrgId,
                StringComparer.Ordinal);
        return new ChangedTasks([
            .. tasks.Where(t => projects.TryGetValue(t.ProjectKey, out var org) && rows.Contains(org))
                .Select(t => new ChangedTask(new TaskNode(t, scope), matching.Contains(t.Id)))
        ], changed.UntilSeq, changed.Truncated);
    }
}
