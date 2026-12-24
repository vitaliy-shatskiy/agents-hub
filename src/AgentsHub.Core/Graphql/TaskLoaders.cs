using System.Globalization;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using GreenDonut;
using HotChocolate.Resolvers;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The request's projects and organisations, read once (a page of 100 rows asks
///     <see cref="IUbtService.ProjectsAsync" /> once),
///     and the organisations a read sees (spec D108): a list the personal ones plus every one its rows can come from; a
///     task's card the
///     personal ones plus its project's own.
/// </summary>
public sealed class TaskScopes(IUbtService ubt)
{
    private const string ContextKey = "agentshub.taskScopes";
    private readonly Lazy<Task<IReadOnlyList<OrgView>>> _orgs = new(() => ubt.OrgsAsync(CancellationToken.None));

    private readonly Lazy<Task<IReadOnlyList<ProjectView>>> _projects = new(() =>
        ubt.ProjectsAsync(CancellationToken.None));

    /// <summary>
    ///     The request's one instance (HotChocolate resolves scoped services per resolver: a DI-scoped cache would read
    ///     per field).
    /// </summary>
    public static TaskScopes Of(IResolverContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = context.ContextData;
        lock (data)
        {
            if (data.TryGetValue(ContextKey, out var found) && found is TaskScopes scopes)
                return scopes;
            var created = new TaskScopes(context.Services.GetRequiredService<IUbtService>());
            data[ContextKey] = created;
            return created;
        }
    }

    /// <summary>
    ///     Forgets the request's projects and organisations: the next <see cref="Of" /> reads them afresh (a write of the
    ///     request may have
    ///     changed them; <see cref="MemoryRequest.Written" />). A <see cref="TaskScopes" /> already taken keeps what it read.
    /// </summary>
    public static void Drop(IResolverContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var data = context.ContextData;
        lock (data)
        {
            data.Remove(ContextKey);
        }
    }

    public async Task<IReadOnlyList<ProjectView>> ProjectsAsync(CancellationToken ct)
    {
        return await _projects.Value.WaitAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<OrgView>> OrgsAsync(CancellationToken ct)
    {
        return await _orgs.Value.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <exception cref="NotFoundException">No such project.</exception>
    public async Task<ProjectView> ProjectAsync(string key, CancellationToken ct)
    {
        return (await ProjectsAsync(ct).ConfigureAwait(false)).FirstOrDefault(p =>
                   string.Equals(p.Key, key, StringComparison.Ordinal))
               ?? throw NotFoundException.Of($"project {key}");
    }

    public async Task<bool> IsWorkAsync(long orgId, CancellationToken ct)
    {
        return (await OrgsAsync(ct).ConfigureAwait(false)).FirstOrDefault(o => o.Id == orgId)?.DataClass ==
               DataClass.Work;
    }

    /// <summary>
    ///     The organisations a list's rows can come from under its filter: the named projects' (of the filter's data class),
    ///     else
    ///     every organisation of the class (<see cref="SiteOrgScope.All" />: every one).
    /// </summary>
    public async Task<IReadOnlyCollection<long>> RowOrgsAsync(IReadOnlyList<string>? projectKeys, SiteOrgScope org,
        CancellationToken ct)
    {
        var orgs = await OrgsAsync(ct).ConfigureAwait(false);
        var ofClass = orgs.Where(o =>
                org == SiteOrgScope.All ||
                o.DataClass == (org == SiteOrgScope.Work ? DataClass.Work : DataClass.Personal))
            .Select(o => o.Id).ToHashSet();
        if (projectKeys is not { Count: > 0 })
            return ofClass;
        return (await ProjectsAsync(ct).ConfigureAwait(false)).Where(p =>
                projectKeys.Contains(p.Key, StringComparer.Ordinal) && ofClass.Contains(p.OrgId))
            .Select(p => p.OrgId).ToHashSet();
    }

    /// <summary>
    ///     A list's redaction scope: the personal organisations plus every one its rows can come from (
    ///     <see cref="RowOrgsAsync" />), so
    ///     no linked task or blocker is blanked that the same answer could show as a row.
    /// </summary>
    public async Task<IReadOnlyCollection<long>> ListScopeAsync(IReadOnlyList<string>? projectKeys, SiteOrgScope org,
        CancellationToken ct)
    {
        var visible = (await OrgsAsync(ct).ConfigureAwait(false)).Where(o => o.DataClass == DataClass.Personal)
            .Select(o => o.Id).ToHashSet();
        visible.UnionWith(await RowOrgsAsync(projectKeys, org, ct).ConfigureAwait(false));
        return visible;
    }

    /// <summary>A task card's: the personal organisations plus its project's own, whatever the toolbar's scope.</summary>
    public Task<IReadOnlyCollection<long>> TaskScopeAsync(string projectKey, CancellationToken ct)
    {
        return ListScopeAsync([projectKey], SiteOrgScope.All, ct);
    }

    /// <summary>The scope as a DataLoader key part.</summary>
    public static string Key(IReadOnlyCollection<long> orgs)
    {
        return string.Join(',', orgs.Order().Select(o => o.ToString(CultureInfo.InvariantCulture)));
    }

    internal static IReadOnlyCollection<long> Parse(string key)
    {
        return key.Length == 0 ? [] : [.. key.Split(',').Select(s => long.Parse(s, CultureInfo.InvariantCulture))];
    }
}

/// <summary>Tasks by internal id, one <see cref="IUbtService.GetTasksAsync" /> per batch.</summary>
public sealed class TaskByIdLoader(IUbtService ubt, IBatchScheduler scheduler, DataLoaderOptions options)
    : BatchDataLoader<long, TaskView>(scheduler, options)
{
    protected override async Task<IReadOnlyDictionary<long, TaskView>> LoadBatchAsync(IReadOnlyList<long> keys,
        CancellationToken cancellationToken)
    {
        return (await ubt.GetTasksAsync(keys, cancellationToken).ConfigureAwait(false)).ToDictionary(t => t.Id);
    }
}

/// <summary>Provenance by task id, one <see cref="IUbtService.ProvenanceAsync" /> per batch.</summary>
public sealed class TaskStatsLoader(IUbtService ubt, IBatchScheduler scheduler, DataLoaderOptions options)
    : BatchDataLoader<long, TaskProvenance>(scheduler, options)
{
    protected override async Task<IReadOnlyDictionary<long, TaskProvenance>> LoadBatchAsync(IReadOnlyList<long> keys,
        CancellationToken cancellationToken)
    {
        return await ubt.ProvenanceAsync(keys, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Project creations by project id, one <see cref="IUbtService.ProjectCreationsAsync" /> per batch.</summary>
public sealed class ProjectCreationLoader(IUbtService ubt, IBatchScheduler scheduler, DataLoaderOptions options)
    : BatchDataLoader<long, ProjectCreation>(scheduler, options)
{
    protected override async Task<IReadOnlyDictionary<long, ProjectCreation>> LoadBatchAsync(IReadOnlyList<long> keys,
        CancellationToken cancellationToken)
    {
        return await ubt.ProjectCreationsAsync(keys, cancellationToken).ConfigureAwait(false);
    }
}

/// <param name="Scope">The organisations the read sees, as <see cref="TaskScopes.Key" />.</param>
public readonly record struct BlockedKey(long Id, string Scope);

/// <summary>
///     Why-blocked lines, one <see cref="IUbtService.ExplainBlockedManyAsync" /> per scope in a batch (a list page
///     has one).
/// </summary>
public sealed class BlockedReasonLoader(IUbtService ubt, IBatchScheduler scheduler, DataLoaderOptions options)
    : BatchDataLoader<BlockedKey, IReadOnlyList<string>>(scheduler, options)
{
    protected override async Task<IReadOnlyDictionary<BlockedKey, IReadOnlyList<string>>> LoadBatchAsync(
        IReadOnlyList<BlockedKey> keys,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<BlockedKey, IReadOnlyList<string>>();
        foreach (var group in keys.GroupBy(k => k.Scope, StringComparer.Ordinal))
        {
            var lines = await ubt
                .ExplainBlockedManyAsync([.. group.Select(k => k.Id)], TaskScopes.Parse(group.Key), cancellationToken)
                .ConfigureAwait(false);
            foreach (var k in group)
                result[k] = lines.TryGetValue(k.Id, out var l) ? l : [];
        }

        return result;
    }
}