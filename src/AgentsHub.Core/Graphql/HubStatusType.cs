using System.Security.Claims;
using AgentsHub.Site;
using AgentsHub.Ubt;
using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>The query root.</summary>
[GraphQLName("Query")]
public sealed class HubQuery
{
    /// <summary>The signed-in user, and for a read-only agent session when it ends and its link's provenance.</summary>
    public async Task<Viewer?> GetViewerAsync(ClaimsPrincipal principal, [Service] ISiteService site,
        CancellationToken ct)
    {
        if (await site.UserAsync(ct).ConfigureAwait(false) is not { } user)
            return null;
        var until = ReadOnlySession.Until(principal);
        var link = until is not null && SiteHosting.Session(principal) is { } session
            ? await site.SigninSessionAsync(session, ct).ConfigureAwait(false)
            : null;
        return new Viewer(user.Name, until, link?.Agent, link?.AgentSession, link?.MadeAt, link?.MadeBy);
    }

    /// <summary>The hub's state for the status bar.</summary>
    public Task<HubStatus> GetHubStatusAsync([Service] HubStatusReader status, CancellationToken ct)
    {
        return status.ReadAsync(ct);
    }

    /// <summary>The projects by key, keyset-paged: 50 per page unless <c>first</c> says otherwise, at most 100.</summary>
    public Task<ProjectConnection> GetProjectsAsync(int? first, string? after, [Service] IUbtService ubt,
        CancellationToken ct)
    {
        return ProjectPage.ReadAsync(ubt, first, after, ct);
    }
}
