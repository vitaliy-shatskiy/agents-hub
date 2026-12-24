using AgentsHub.Ubt;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>The Activity feed: the task changes of the projects, newest first, 50 per page.</summary>
[ExtendObjectType(OperationTypeNames.Query)]
public sealed class ActivityQueries
{
    public const int MaxActivity = 50;

    /// <summary>
    ///     Task, note, label and link changes of the projects (none = every one) of the organisations <paramref name="org" />
    ///     admits, newest
    ///     first.
    /// </summary>
    public async Task<ActivityConnection> GetActivityAsync([Service] IUbtService ubt, IResolverContext context,
        CancellationToken ct, IReadOnlyList<string>? projects = null,
        SiteOrgScope org = SiteOrgScope.All, AuthorKind? author = null, int? first = MaxActivity, string? after = null)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        long? before = after is null ? null : TaskCursor.Decode<long>(TaskCursor.Activity, after);
        // the list rule of tasks: rows from the organisations the filter admits; the redaction scope is the personal ones plus those
        IReadOnlyList<string>? keys = null;
        IReadOnlyCollection<long>? scope = null;
        if (projects is { Count: > 0 } || org != SiteOrgScope.All)
        {
            var scopes = TaskScopes.Of(context);
            var rowOrgs = await scopes.RowOrgsAsync(projects, org, ct).ConfigureAwait(false);
            keys =
            [
                .. (await scopes.ProjectsAsync(ct).ConfigureAwait(false))
                .Where(p => rowOrgs.Contains(p.OrgId) &&
                            (projects is not { Count: > 0 } || projects.Contains(p.Key, StringComparer.Ordinal)))
                .Select(p => p.Key)
            ];
            scope = await scopes.ListScopeAsync(projects, org, ct).ConfigureAwait(false);
        }

        var page = await ubt
            .ActivityAsync(keys, before, TaskCursor.Take(first, MaxActivity, MaxActivity), author, scope, ct)
            .ConfigureAwait(false);
        var edges = page.Items.Select(i =>
            new ActivityEdge(TaskCursor.Encode(TaskCursor.Activity, i.Change.Seq), new SiteActivityItem(i))).ToList();
        return new ActivityConnection(edges, PageInfo.Forward(edges, e => e.Cursor, page.HasMore));
    }
}
