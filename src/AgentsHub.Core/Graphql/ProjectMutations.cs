using System.Security.Claims;
using AgentsHub.Site;
using AgentsHub.Ubt;
using HotChocolate;
using HotChocolate.Types;
using HotChocolate.Types.Relay;

namespace AgentsHub.Core.Graphql;

/// <summary>The site's project writes (D184).</summary>
[ExtendObjectType(OperationTypeNames.Mutation)]
public sealed class ProjectMutations
{
    /// <summary>
    ///     The owner confirms a project an agent created: confirmed, with the next colour slot; a confirmed one changes
    ///     nothing.
    /// </summary>
    public async Task<ProjectNode> ConfirmProjectAsync([ID("Project")] string id, [Service] IUbtService ubt,
        [Service] ISiteChangeContext site,
        ClaimsPrincipal user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ubt);
        return new ProjectNode(await ubt.ConfirmProjectAsync(id, TaskMutations.Ctx(site, user), ct)
            .ConfigureAwait(false));
    }
}
