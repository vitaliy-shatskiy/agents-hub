using System.Security.Claims;
using AgentsHub.Site;
using HotChocolate;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>The passkeys query.</summary>
[ExtendObjectType(OperationTypeNames.Query)]
public sealed class PasskeyQueries
{
    /// <summary>The site user's live passkeys, oldest first, at most 50.</summary>
    public Task<PasskeyList> GetPasskeysAsync(ClaimsPrincipal user, [Service] ISiteService site, CancellationToken ct)
    {
        return PasskeyList.ReadAsync(site, user, PasskeyList.Max, ct);
    }
}
