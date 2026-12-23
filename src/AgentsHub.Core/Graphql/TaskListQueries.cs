using AgentsHub.Storage;
using AgentsHub.Ubt;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>The task list's reads: keyset pages, counts, the saved views' counts, a task by display id.</summary>
[ExtendObjectType(OperationTypeNames.Query)]
public sealed class TaskListQueries
{
    public const int MaxFirst = 100;

    /// <summary>Every status but done and dropped.</summary>
    public static readonly IReadOnlyList<string> LiveStatuses =
        ["open", "in_progress", "blocked", "waiting", "deferred", "watch"];

    /// <summary>The six saved views of the tree over a scope (mirrored by the web's <c>savedViewFilter</c>).</summary>
    public static IReadOnlyList<(string Id, TaskFilter Filter)> SavedViews(TaskFilter scope, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return
        [
            ("waiting", scope with { Labels = [TaskNode.NeedsOwner], Statuses = LiveStatuses }),
            ("ready", scope with { ReadyOnly = true }),
            ("in-progress", scope with { Statuses = ["in_progress"] }),
            ("blocked", scope with { Statuses = ["blocked"] }),
            ("by-agent", scope with { Labels = ["by-agent"], Statuses = LiveStatuses }),
            ("recent", scope with { ChangedSince = now.AddHours(-24) })
        ];
    }

    /// <summary>The tasks matching the filter in the order, keyset-paged: 100 per page at most.</summary>
    public async Task<TaskConnection> GetTasksAsync(TaskFilterInput filter, [Service] IUbtService ubt,
        IResolverContext context, CancellationToken ct,
        TaskOrder orderBy = TaskOrder.UpdatedDesc, int? first = MaxFirst, string? after = null)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(ubt);
        var scopes = TaskScopes.Of(context);
        var key = after is null ? null : TaskCursor.Decode<TaskKey>(TaskCursor.Tasks, after);
        var slice = await ubt
            .QueryTasksAsync(filter.ToFilter(), orderBy, key, TaskCursor.Take(first, MaxFirst, MaxFirst), ct)
            .ConfigureAwait(false);
        var scope = await scopes.ListScopeAsync(filter.Projects, filter.Org, ct).ConfigureAwait(false);
        var edges = slice.Tasks.Select(t => new TaskEdge(TaskCursor.Of(TaskKey.Of(t)), new TaskNode(t, scope)))
            .ToList();
        return new TaskConnection(edges, PageInfo.Forward(edges, e => e.Cursor, slice.HasMore), slice.Total);
    }

    /// <summary>The counts of the footer, the tree and the board for the filter (one function: they always agree).</summary>
    public async Task<TaskCountsResult> GetTaskCountsAsync(TaskFilterInput filter, [Service] IUbtService ubt,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(ubt);
        return TaskCountsResult.Of(await ubt.CountTasksAsync(filter.ToFilter(), ct).ConfigureAwait(false));
    }

    /// <summary>The six saved views' counts in the scope: waiting, ready, in-progress, blocked, by-agent, recent.</summary>
    public async Task<IReadOnlyList<ViewCount>> GetViewCountsAsync([Service] IUbtService ubt,
        [Service] TimeProvider time, CancellationToken ct,
        IReadOnlyList<string>? projects = null, SiteOrgScope org = SiteOrgScope.All)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        ArgumentNullException.ThrowIfNull(time);
        var counts = new List<ViewCount>();
        foreach (var (id, f) in SavedViews(new TaskFilter(projects, TaskFilterInput.Scope(org)), time.GetUtcNow()))
            counts.Add(new ViewCount(id, (await ubt.CountTasksAsync(f, ct).ConfigureAwait(false)).Total));
        return counts;
    }

    /// <summary>A task by its display id (the card; its own project's scope, whatever the toolbar's); null when there is none.</summary>
    public async Task<TaskNode?> GetTaskAsync(string displayId, [Service] IUbtService ubt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        try
        {
            return new TaskNode(await ubt.GetTaskAsync(TaskRef.Parse(displayId), ct).ConfigureAwait(false));
        }
        catch (NotFoundException)
        {
            return null;
        }
    }
}
