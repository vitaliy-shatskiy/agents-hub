using AgentsHub.Site;
using AgentsHub.Storage;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace AgentsHub.Core;

/// <summary>
///     The site's provenance from the request: agent <c>owner</c>, session <c>site:&lt;sign-in session id&gt;</c> once
///     signed in,
///     <c>site:signin</c> during the sign-in and enrolment ceremonies (D104).
/// </summary>
internal sealed class SiteChangeContext(IHttpContextAccessor http, IOptions<IdentityPasskeyOptions> passkeys)
    : ISiteChangeContext
{
    public const string SessionClaim = "agentshub:site-session";

    /// <summary>The claim that carries the base64url credential id of the passkey the session signed in with.</summary>
    public const string CredentialClaim = "agentshub:site-credential";

    public ChangeContext Current =>
        new(http.HttpContext?.User.FindFirst(SessionClaim)?.Value is { } id ? $"site:{id}" : "site:signin", null, null,
            "owner", null);

    public string RpId => passkeys.Value.ServerDomain ?? "localhost";
}
