using System.Buffers.Text;
using System.Security.Claims;
using AgentsHub.Site;
using HotChocolate;
using HotChocolate.Types;
using HotChocolate.Types.Relay;

namespace AgentsHub.Core.Graphql;

/// <summary>A live passkey of the site user (Settings > Passkeys), a Relay node identified by its credential id.</summary>
[Node]
[GraphQLName("Passkey")]
public sealed class PasskeyNode(PasskeyView view, bool thisSession, bool removable)
{
    /// <summary>The credential id; the node id is built from it.</summary>
    public string Id => CredentialId;

    /// <summary>The credential id, base64url: the subject of the removal's step-up.</summary>
    public string CredentialId { get; } = Base64Url.EncodeToString(view.Info.CredentialId);

    public string? Name => view.Name;

    /// <summary>The relying party id the passkey was registered for.</summary>
    public string Hostname => view.RpId;

    public DateTimeOffset CreatedAt => view.CreatedAt;

    public DateTimeOffset? LastUsedAt => view.LastUsedAt;

    /// <summary>
    ///     This browser signed in with it; false everywhere for a sign-in from before the site kept the passkey in its
    ///     cookie.
    /// </summary>
    public bool ThisSession => thisSession;

    /// <summary>Another live passkey has the same host name: the last one of a host name stays (D119).</summary>
    public bool Removable => removable;

    [NodeResolver]
    public static async Task<PasskeyNode?> GetAsync(string id, ClaimsPrincipal user, [Service] ISiteService site,
        CancellationToken ct)
    {
        return (await PasskeyList.ReadAsync(site, user, int.MaxValue, ct).ConfigureAwait(false)).Items
            .FirstOrDefault(p => string.Equals(p.CredentialId, id, StringComparison.Ordinal));
    }
}
