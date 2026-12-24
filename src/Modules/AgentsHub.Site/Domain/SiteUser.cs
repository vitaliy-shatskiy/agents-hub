using AgentsHub.Storage;

namespace AgentsHub.Site;

/// <summary>The site's single user (D106): at most one row.</summary>
[LogEntity("site-user")]
public sealed class SiteUser : ILogged
{
    public const long TheId = 1;

    public string Name { get; set; } = "";

    /// <summary>
    /// The WebAuthn user handle: random, so no other relying party on <c>localhost</c> shares it
    /// (an authenticator replaces a passkey of the same relying party and handle).
    /// </summary>
    public string UserHandle { get; set; } = "";

    /// <summary>A new one ends every signed-in session. Kept in the unlogged <c>site_UserStamp</c>, never in the change log.</summary>
    public string SecurityStamp { get; set; } = "";

    public long Id { get; set; }

    public long Revision { get; set; }
}