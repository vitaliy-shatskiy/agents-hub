using System.Buffers.Text;
using System.Security.Claims;
using AgentsHub.Site;

namespace AgentsHub.Core.Graphql;

/// <summary>The live passkeys, oldest first, at most 50, and how many host names they cover.</summary>
public sealed record PasskeyList(IReadOnlyList<PasskeyNode> Items, int Hostnames)
{
    public const int Max = 50;

    internal static async Task<PasskeyList> ReadAsync(ISiteService site, ClaimsPrincipal user, int take,
        CancellationToken ct)
    {
        // a read-only agent session sees no passkey: a credential id is the subject of the owner's step-up
        if (ReadOnlySession.Is(user))
            return new PasskeyList([], 0);
        var live = await site.PasskeysAsync(ct).ConfigureAwait(false);
        var signedInWith = SiteHosting.Credential(user);
        var items = live.Take(take).Select(p => new PasskeyNode(p,
            signedInWith is not null && string.Equals(Base64Url.EncodeToString(p.Info.CredentialId), signedInWith,
                StringComparison.Ordinal),
            live.Count(o => string.Equals(o.RpId, p.RpId, StringComparison.Ordinal)) > 1)).ToList();
        return new PasskeyList(items, live.Select(p => p.RpId).Distinct(StringComparer.Ordinal).Count());
    }
}
