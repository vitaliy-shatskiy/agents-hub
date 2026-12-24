using AgentsHub.Storage;
using Microsoft.AspNetCore.Identity;

namespace AgentsHub.Site;

/// <summary>The site's single user, its passkeys and one-time enrolment tokens (D106); every write goes through the hub writer.</summary>
public interface ISiteService
{
    /// <summary>Creates the user on the first call.</summary>
    Task<SiteUserView> EnsureUserAsync(ChangeContext ctx, CancellationToken ct);

    /// <summary>Null before <see cref="EnsureUserAsync"/>.</summary>
    Task<SiteUser?> UserAsync(CancellationToken ct);

    /// <summary>Writes the user's name and security stamp (Identity's update).</summary>
    /// <exception cref="ConcurrencyConflictException"><paramref name="user" />'s revision is not the stored one.</exception>
    /// <exception cref="NotFoundException">No site user.</exception>
    Task UpdateUserAsync(SiteUser user, ChangeContext ctx, CancellationToken ct);

    /// <summary>Raised after a committed <see cref="UpdateUserAsync"/> changed the security stamp: every earlier sign-in has ended.</summary>
    event EventHandler? StampRotated;

    /// <summary>The token is random; only its SHA-256 is stored.</summary>
    Task<EnrollLink> IssueEnrollTokenAsync(TimeSpan ttl, ChangeContext ctx, CancellationToken ct);

    /// <summary>Null unless the token is issued, unused and unexpired. Writes nothing.</summary>
    Task<DateTimeOffset?> EnrollTokenLiveUntilAsync(string token, CancellationToken ct);

    /// <summary>
    /// One transaction: with a live token and a credential id never stored (removed ones included), uses the token and adds the passkey;
    /// otherwise writes nothing and returns false.
    /// </summary>
    Task<bool> RegisterWithTokenAsync(string token, UserPasskeyInfo passkey, string rpId, ChangeContext ctx,
        CancellationToken ct);

    /// <summary>A read-only link, good for one session that ends when the link does; only the token's SHA-256 is stored.</summary>
    /// <exception cref="RefusedException"><paramref name="minutes"/> is not 1 to 480; nothing is written.</exception>
    Task<SigninLinkIssued> IssueSigninLinkAsync(int minutes, string? agent, ChangeContext ctx, CancellationToken ct);

    /// <summary>Null unless the link is issued, unused and unexpired. Spends nothing.</summary>
    Task<DateTimeOffset?> SigninLinkLiveUntilAsync(string token, CancellationToken ct);

    /// <summary>Uses a live link and returns when its session ends; otherwise writes nothing and returns null.</summary>
    Task<DateTimeOffset?> RedeemSigninLinkAsync(string token, string session, ChangeContext ctx, CancellationToken ct);

    /// <summary>Null when the session is signed out, expired or unknown.</summary>
    Task<DateTimeOffset?> SigninSessionLiveUntilAsync(string session, CancellationToken ct);

    /// <summary>Null when no redeemed link carries that session.</summary>
    Task<SigninSessionView?> SigninSessionAsync(string session, CancellationToken ct);

    /// <summary>False, and nothing written, when no session of that id is open.</summary>
    Task<bool> EndSigninSessionAsync(string session, ChangeContext ctx, CancellationToken ct);

    /// <summary>The live passkeys, oldest first.</summary>
    Task<IReadOnlyList<PasskeyView>> PasskeysAsync(CancellationToken ct);

    /// <summary>
    ///     Adds the passkey for <paramref name="rpId" />, or updates the stored one with the same credential id (flags, name,
    ///     last
    ///     use; the sign count only upwards).
    /// </summary>
    /// <exception cref="RefusedException">That passkey was removed from the site.</exception>
    Task AddOrUpdatePasskeyAsync(UserPasskeyInfo passkey, string rpId, ChangeContext ctx, CancellationToken ct);

    /// <exception cref="RefusedException">It is the last live passkey of its host name (D119).</exception>
    /// <exception cref="NotFoundException">No live passkey has that credential id.</exception>
    Task RemovePasskeyAsync(byte[] credentialId, ChangeContext ctx, CancellationToken ct);
}

/// <summary>
/// The provenance of a site request's writes: agent <c>owner</c>, session <c>site:&lt;sign-in session id&gt;</c> or <c>site:signin</c>
/// during sign-in and enrolment (D104), plus the passkey relying party id.
/// </summary>
public interface ISiteChangeContext
{
    ChangeContext Current { get; }

    string RpId { get; }
}

public sealed record SiteUserView(long Id, string Name, string UserHandle);

public sealed record EnrollLink(string Token, DateTimeOffset ExpiresAt);

/// <summary><c>ExpiresAt</c> bounds both the unused link and the session it opens.</summary>
public sealed record SigninLinkIssued(string Token, DateTimeOffset ExpiresAt, int Minutes);

public sealed record SigninSessionView(
    string? Agent,
    string? AgentSession,
    DateTimeOffset MadeAt,
    string? MadeBy,
    DateTimeOffset Until);

/// <summary>A live passkey; <see cref="Info" /> is what Identity's passkey handler reads.</summary>
public sealed record PasskeyView(
    string? Name,
    string RpId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt,
    UserPasskeyInfo Info);