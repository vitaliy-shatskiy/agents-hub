using System.Globalization;
using System.Text;
using AgentsHub.Ubt;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>One change of the feed, the task it belongs to (a link's: its source) and the project.</summary>
[GraphQLName("ActivityItem")]
public sealed class SiteActivityItem(ActivityItem item)
{
    /// <summary>Opaque, stable across reads and unique per change row and item kind: Relay stores each event once under it.</summary>
    [GraphQLType(typeof(NonNullType<IdType>))]
    public string Id => Convert.ToBase64String(Encoding.UTF8.GetBytes(
        string.Create(CultureInfo.InvariantCulture, $"ActivityItem:{item.Change.Seq}:{item.Change.Kind}")));

    public HistoryEntry Entry => HistoryEntry.Of(item.Change);

    public string? TaskDisplayId => item.TaskDisplayId;

    public async Task<ProjectNode> GetProjectAsync(IResolverContext context, CancellationToken ct)
    {
        return new ProjectNode(await TaskScopes.Of(context).ProjectAsync(item.ProjectKey, ct).ConfigureAwait(false));
    }
}
