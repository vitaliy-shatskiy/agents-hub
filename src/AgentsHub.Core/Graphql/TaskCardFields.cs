using System.Globalization;
using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Memory;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The task card's reads, all in the card's scope (the personal organisations and the task's project's own), whatever
///     the toolbar's (spec D108).
/// </summary>
[ExtendObjectType(typeof(TaskNode))]
public sealed class TaskCardFields
{
    public const int MaxNotes = 50, MaxLinks = 100, DefaultHistory = 20, MaxHistory = 100, MaxNeighbours = 20;

    /// <summary>Notes oldest first, 50 per page.</summary>
    public async Task<NoteConnection> GetNotesAsync([Parent] TaskNode task, [Service] IUbtService ubt,
        CancellationToken ct, int? first = MaxNotes,
        string? after = null)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(ubt);
        var afterId = after is null ? 0 : TaskCursor.Decode<long>(TaskCursor.Notes, after);
        var page = await ubt.NotesPageAsync(Ref(task), afterId, TaskCursor.Take(first, MaxNotes, MaxNotes), ct)
            .ConfigureAwait(false);
        var edges = page.Notes.Select(n => new NoteEdge(TaskCursor.Encode(TaskCursor.Notes, n.Id), SiteNote.Of(n)))
            .ToList();
        return new NoteConnection(edges, PageInfo.Forward(edges, e => e.Cursor, page.HasMore), page.Total);
    }

    /// <summary>Live links, readiness types first then by id, at most 100, and how many there are.</summary>
    public async Task<TaskLinks> GetLinksAsync([Parent] TaskNode task, [Service] IUbtService ubt,
        IResolverContext context, CancellationToken ct,
        int? first = MaxLinks)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(ubt);
        var scope = await CardScopeAsync(task, context, ct).ConfigureAwait(false);
        var page = await ubt.TaskLinksAsync(Ref(task), TaskCursor.Take(first, MaxLinks, MaxLinks), scope, ct)
            .ConfigureAwait(false);
        return new TaskLinks([
            .. page.Links.Select(l => new SiteTaskLink(l.Id, l.Type, l.Outgoing, LinkTypes.AffectsReadiness(l.Type),
                l.OtherDisplayId,
                l.Other is { } o ? new TaskNode(o, scope) : null))
        ], page.Total);
    }

    /// <summary>
    ///     The task's changes, newest first, 20 per page (at most 100); <paramref name="field" /> keeps the task rows
    ///     that changed it.
    /// </summary>
    public async Task<HistoryConnection> GetHistoryAsync([Parent] TaskNode task, [Service] IUbtService ubt,
        CancellationToken ct, int? first = DefaultHistory,
        string? after = null, string? field = null, AuthorKind? author = null)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(ubt);
        long? before = after is null ? null : TaskCursor.Decode<long>(TaskCursor.History, after);
        var page = await ubt
            .TaskHistoryAsync(Ref(task), before, TaskCursor.Take(first, DefaultHistory, MaxHistory), field, author, ct)
            .ConfigureAwait(false);
        var edges = page.Items
            .Select(i => new HistoryEdge(TaskCursor.Encode(TaskCursor.History, i.Seq), HistoryEntry.Of(i))).ToList();
        return new HistoryConnection(edges, PageInfo.Forward(edges, e => e.Cursor, page.HasMore), page.Total);
    }

    /// <summary>
    ///     The task as it was at <paramref name="at" />, its labels and links then; null before it existed. Read-only by
    ///     construction.
    /// </summary>
    public async Task<TaskVersion?> GetAsOfAsync([Parent] TaskNode task, DateTimeOffset at, [Service] IUbtService ubt,
        IResolverContext context,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(ubt);
        var scope = await CardScopeAsync(task, context, ct).ConfigureAwait(false);
        return await ubt.TaskSnapshotAsync(Ref(task), at, scope, ct).ConfigureAwait(false) is { } v
            ? TaskVersion.Of(v, at)
            : null;
    }

    /// <summary>
    ///     The task's graph neighbours one hop away, at most 20, in the card's scope: a node of another organisation is not
    ///     listed, a
    ///     fact the scope may not see is neither listed nor counted (it takes no slot). Graph off, or no node for the task:
    ///     none.
    /// </summary>
    public async Task<IReadOnlyList<GraphNeighbour>> GetNeighboursAsync([Parent] TaskNode task,
        IResolverContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(context);
        if (context.Services.GetService<IGraphService>() is not { } graph)
            return [];
        var scopes = TaskScopes.Of(context);
        var orgs = await CardScopeAsync(task, context, ct).ConfigureAwait(false);
        var project = await scopes.ProjectAsync(task.View.ProjectKey, ct).ConfigureAwait(false);
        // the explorer's walk: a node the card's scope does not see takes no slot and is never listed (D108, architecture 8.1, V6)
        var seen = GraphMemory.Of(context, graph, OrgScope.ForProject(project.Id), orgs);
        var admit = seen.Admit;
        graph = await seen.EdgesAsync(ct).ConfigureAwait(false);
        var self = new NodeRef(NodeKinds.Task, task.DisplayId);
        WalkSet walk;
        try
        {
            walk = await graph.WalkAsync(new WalkQuery(self, 1, null, orgs, MaxNeighbours, admit), ct)
                .ConfigureAwait(false);
        }
        catch (NotFoundException)
        {
            return []; // the task has no node yet, or it is outside the scope
        }

        if (walk.Nodes.Count == 0)
            return [];
        var steps = (await graph.EdgesAmongAsync([walk.Start.Id, .. walk.Nodes.Select(n => n.Node.Id)], null, orgs,
            [.. walk.Nodes.Select(n => n.ViaEdgeId)],
            walk.Nodes.Count, ct).ConfigureAwait(false)).Edges.ToDictionary(e => e.Id);
        return
        [
            .. walk.Nodes.Where(n => steps.ContainsKey(n.ViaEdgeId))
                .Select(n => GraphNeighbour.Of(n, steps[n.ViaEdgeId], self))
        ];
    }

    private static TaskRef Ref(TaskNode task)
    {
        return TaskRef.Parse("#" + task.Id.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>The card's scope; a task read inside a list keeps the list's.</summary>
    private static Task<IReadOnlyCollection<long>> CardScopeAsync(TaskNode task, IResolverContext context,
        CancellationToken ct)
    {
        return task.ScopeAsync(TaskScopes.Of(context), ct);
    }
}
