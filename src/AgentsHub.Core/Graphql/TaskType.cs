using System.Collections.Frozen;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Persistence;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types.Relay;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     A task's status on the site: the display statuses (<c>BLOCKED</c> = a blocked open or in-progress task) and, for
///     <c>storedStatus</c>, the stored ones (never <c>BLOCKED</c>).
/// </summary>
[GraphQLName("TaskStatus")]
public enum SiteTaskStatus
{
    Open,
    InProgress,
    Blocked,
    Waiting,
    Deferred,
    Watch,
    Done,
    Dropped
}

/// <summary>Which organisations a list reads: every one, the personal ones, the work ones.</summary>
[GraphQLName("OrgScope")]
public enum SiteOrgScope
{
    All,
    Personal,
    Work
}

/// <summary>The site's status words and the module's, one to one.</summary>
public static class SiteStatuses
{
    private const string Blocked = "blocked";

    private static readonly FrozenDictionary<string, SiteTaskStatus> ByWord = Enum.GetValues<ItemStatus>()
        .ToDictionary(ItemStatusConverter.ToText, s => Enum.Parse<SiteTaskStatus>(s.ToString()), StringComparer.Ordinal)
        .Append(new KeyValuePair<string, SiteTaskStatus>(Blocked, SiteTaskStatus.Blocked))
        .ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<SiteTaskStatus, string> Words =
        ByWord.ToFrozenDictionary(x => x.Value, x => x.Key);

    /// <summary>A display status word (<see cref="TaskView.DisplayStatus" />, a count's key) as the GraphQL enum.</summary>
    public static SiteTaskStatus FromWord(string word)
    {
        return ByWord.TryGetValue(word, out var s)
            ? s
            : throw new InvalidOperationException($"unknown status word '{word}'");
    }

    public static string Word(SiteTaskStatus s)
    {
        return Words[s];
    }

    public static SiteTaskStatus Of(ItemStatus s)
    {
        return FromWord(ItemStatusConverter.ToText(s));
    }

    /// <summary>A target status of a write; <c>BLOCKED</c> is never one (it comes from links).</summary>
    public static ItemStatus Stored(SiteTaskStatus s)
    {
        return s == SiteTaskStatus.Blocked
            ? throw new RefusedException("Blocked comes from links: add a blocks link instead")
            : ItemStatusConverter.FromText(Words[s]);
    }
}

/// <summary>A task, a Relay node identified by its internal id.</summary>
/// <remarks>
///     <paramref name="listScope" />: the organisations a list read sees (a linked task or blocker outside them shows its
///     display id
///     only); null = the card's scope, the personal organisations and the task's project's own.
/// </remarks>
[Node]
[GraphQLName("Task")]
public sealed class TaskNode(TaskView view, IReadOnlyCollection<long>? listScope = null)
{
    /// <summary>The label that puts a task in "Waiting for you".</summary>
    public const string NeedsOwner = "needs-owner";

    internal TaskView View => view;

    internal IReadOnlyCollection<long>? ListScope => listScope;

    /// <summary>The internal id; the node id is built from it.</summary>
    public long Id => view.Id;

    /// <summary>The internal id: a <c>task</c> change event's <c>entityId</c>.</summary>
    public long RowId => view.Id;

    public string DisplayId => view.DisplayId;

    public string Type => view.Type;
    public string Title => view.Title;

    /// <summary>The display status: <c>BLOCKED</c> for a blocked open or in-progress task.</summary>
    public SiteTaskStatus Status => SiteStatuses.FromWord(view.DisplayStatus);

    /// <summary>The stored status, never <c>BLOCKED</c> (the board places a started blocked task under in progress).</summary>
    public SiteTaskStatus StoredStatus => SiteStatuses.Of(view.Status);

    public bool IsBlocked => view.IsBlocked;

    public Priority Priority => view.Priority;
    public TaskSize? Size => view.Size;

    /// <summary>Hours, rounded to 2 places.</summary>
    public double? Hours => view.Hours is { } h ? Math.Round((double)h, 2) : null;

    public string? Description => view.Description;
    public string? Design => view.Design;
    public string? Acceptance => view.Acceptance;
    public DateTimeOffset? DeferUntil => view.DeferUntil;
    public DateTimeOffset? DueAt => view.DueAt;
    public string? ExternalSystem => view.ExternalSystem;
    public string? ExternalId => view.ExternalId;
    public string? ClaimedBy => view.ClaimedBy;
    public DateTimeOffset? ClosedAt => view.ClosedAt;
    public string? ClosedReason => view.ClosedReason;
    public IReadOnlyList<string> Labels => view.Labels;

    /// <summary>Labelled <c>needs-owner</c>.</summary>
    public bool WaitingForOwner => view.Labels.Contains(NeedsOwner, StringComparer.Ordinal);

    public long Revision => view.Revision;
    public DateTimeOffset CreatedAt => view.CreatedAt;
    public DateTimeOffset UpdatedAt => view.UpdatedAt;

    public async Task<ProjectNode> GetProjectAsync(IResolverContext context, CancellationToken ct)
    {
        return new ProjectNode(await TaskScopes.Of(context).ProjectAsync(view.ProjectKey, ct).ConfigureAwait(false));
    }

    /// <summary>The task's organisation is a work one.</summary>
    public async Task<bool> GetWorkAsync(IResolverContext context, CancellationToken ct)
    {
        var scopes = TaskScopes.Of(context);
        return await scopes
            .IsWorkAsync((await scopes.ProjectAsync(view.ProjectKey, ct).ConfigureAwait(false)).OrgId, ct)
            .ConfigureAwait(false);
    }

    /// <summary>Why the task is blocked, one line per blocker; empty when it is not blocked.</summary>
    public async Task<IReadOnlyList<string>> GetBlockedReasonAsync(BlockedReasonLoader loader, IResolverContext context,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(loader);
        if (!view.IsBlocked)
            return [];
        var scope = await ScopeAsync(TaskScopes.Of(context), ct).ConfigureAwait(false);
        return await loader.LoadAsync(new BlockedKey(view.Id, TaskScopes.Key(scope)), ct).ConfigureAwait(false) ?? [];
    }

    /// <summary>Who created it, who last changed it, its versions and the agents' tokens.</summary>
    public async Task<TaskStats> GetStatsAsync(TaskStatsLoader loader, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(loader);
        var p = await loader.LoadAsync(view.Id, ct).ConfigureAwait(false);
        if (p is null)
        {
            var created = new Provenance(view.CreatedAt, null, null, null, null, null);
            return new TaskStats(created, new Provenance(view.UpdatedAt, null, null, null, null, null), 0, 0);
        }

        return new TaskStats(p.Created, p.LastChange, p.Versions, p.AgentTokens);
    }

    /// <summary>The organisations this task's reads see: the list's, else the card's.</summary>
    internal async Task<IReadOnlyCollection<long>> ScopeAsync(TaskScopes scopes, CancellationToken ct)
    {
        return listScope ?? await scopes.TaskScopeAsync(view.ProjectKey, ct).ConfigureAwait(false);
    }

    [NodeResolver]
    public static async Task<TaskNode?> GetAsync(long id, TaskByIdLoader loader, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(loader);
        return await loader.LoadAsync(id, ct).ConfigureAwait(false) is { } v ? new TaskNode(v) : null;
    }
}

/// <param name="Versions">The task's own log rows.</param>
/// <param name="AgentTokens">Tokens of every row of the task, its notes, labels and links whose agent is not the owner.</param>
public sealed record TaskStats(Provenance Created, Provenance LastChange, int Versions, long AgentTokens);

public sealed record TaskEdge(string Cursor, TaskNode Node);

/// <param name="TotalCount">Every task the filter matches: the footer's number.</param>
public sealed record TaskConnection(IReadOnlyList<TaskEdge> Edges, PageInfo PageInfo, int TotalCount);

public sealed record StatusCount(SiteTaskStatus Status, int Count);

/// <param name="ByBoardColumn">The board's columns: a started blocked task counts under in progress.</param>
[GraphQLName("TaskCounts")]
public sealed record TaskCountsResult(
    int Total,
    IReadOnlyList<StatusCount> ByStatus,
    IReadOnlyList<StatusCount> ByBoardColumn)
{
    internal static TaskCountsResult Of(TaskCounts c)
    {
        return new TaskCountsResult(c.Total,
            [.. c.ByStatus.Select(x => new StatusCount(SiteStatuses.FromWord(x.Key), x.Value))],
            [.. c.ByBoardColumn.Select(x => new StatusCount(SiteStatuses.FromWord(x.Key), x.Value))]);
    }
}

/// <summary>A saved view of the tree and how many tasks it holds in the scope.</summary>
public sealed record ViewCount(string View, int Count);