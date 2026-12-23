using System.Security.Claims;
using AgentsHub.Site;
using HotChocolate;
using Microsoft.AspNetCore.Identity;

namespace AgentsHub.Core.Graphql;

/// <summary>The mutation root.</summary>
public sealed class Mutation
{
    /// <summary>Ends this browser's sign-in and every other one: the security stamp rotates and open subscriptions end.</summary>
    public async Task<bool> SignOutAsync(ClaimsPrincipal user, [Service] SignInManager<SiteUser> signIn,
        [Service] SiteSessions sessions)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(signIn);
        return await SiteHosting.SignOutEverywhereAsync(user, signIn, sessions).ConfigureAwait(false)
            ? true
            : throw new InvalidOperationException("the security stamp could not be rotated: nothing was signed out");
    }

    /// <summary>
    ///     Runs the agent usage exporter once (or the configured export task, waiting up to 60 s) and reads the snapshot with
    ///     its runs in [from, to). <c>error</c>: no new snapshot was written; the snapshot is the previous one.
    /// </summary>
    public async Task<AgentUsageRefresh> RefreshAgentUsageAsync([Service] AgentUsageExporter usage,
        CancellationToken ct, DateTimeOffset? from = null,
        DateTimeOffset? to = null)
    {
        ArgumentNullException.ThrowIfNull(usage);
        var error = await usage.RefreshAsync().WaitAsync(ct).ConfigureAwait(false);
        return new AgentUsageRefresh(await usage.ReadAsync(from, to, ct).ConfigureAwait(false), error);
    }
}