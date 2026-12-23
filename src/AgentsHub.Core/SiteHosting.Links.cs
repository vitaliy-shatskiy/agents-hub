using System.Net.Mime;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentsHub.Site;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

namespace AgentsHub.Core;

// The enrolment and read-only sign-in link endpoints of SiteHosting.
public static partial class SiteHosting
{

    /// <summary>
    ///     The enrolment ceremony (D106, D123): <c>options</c> answers 403 unless the token is live, else the passkey creation
    ///     options
    ///     for the site user plus <c>linkExpiresAt</c>; <c>complete</c> answers 410 for a token no longer live, 400 for an
    ///     attestation that fails, then in one write uses
    ///     the token and adds the passkey (410 when the token went meanwhile) and signs in (204).
    /// </summary>
    private static void MapEnroll(RouteGroupBuilder enroll)
    {
        enroll.MapPost("/options",
            async (EnrollBody body, ISiteService site, ISiteChangeContext changes, SignInManager<SiteUser> signIn,
                CancellationToken ct) =>
            {
                if (body.Token is not { } token ||
                    await site.EnrollTokenLiveUntilAsync(token, ct).ConfigureAwait(false) is not { } expires)
                    return Results.StatusCode(StatusCodes.Status403Forbidden);
                var user = await site.EnsureUserAsync(changes.Current, ct).ConfigureAwait(false);
                var options = JsonNode.Parse(await signIn.MakePasskeyCreationOptionsAsync(new PasskeyUserEntity
                {
                    Id = user.UserHandle, Name = user.Name, DisplayName = user.Name
                }).ConfigureAwait(false))!.AsObject();
                // for the page: when the link stops working (the host name it binds to is rp.id); the browser's parser ignores the extra member
                options["linkExpiresAt"] = expires;
                return Results.Content(options.ToJsonString(), MediaTypeNames.Application.Json);
            });
        enroll.MapPost("/complete",
            async (EnrollBody body, ISiteService site, ISiteChangeContext changes, SignInManager<SiteUser> signIn,
                CancellationToken ct) =>
            {
                if (body.Token is not { } token || body.Credential is not
                    { ValueKind: JsonValueKind.Object } credential)
                    return Results.BadRequest();
                if (await site.EnrollTokenLiveUntilAsync(token, ct).ConfigureAwait(false) is null)
                    return LinkGone();
                // Identity keeps the ceremony state in a short-lived cookie (5 minutes by default, not verified here): a prompt left open
                // longer answers 400 below rather than D123's 410
                var attestation = await signIn.PerformPasskeyAttestationAsync(credential.GetRawText())
                    .ConfigureAwait(false);
                if (!attestation.Succeeded)
                    return Results.BadRequest(new { error = "attestation-failed" });
                if (!await site.RegisterWithTokenAsync(token, attestation.Passkey, changes.RpId, changes.Current, ct)
                        .ConfigureAwait(false))
                    return LinkGone();
                await SignInAsync(signIn, site, attestation.Passkey.CredentialId, ct).ConfigureAwait(false);
                return Results.NoContent();
            });
    }

    /// <summary>
    ///     Redeems a read-only sign-in link: <c>GET /signin-link?token=...&amp;next=...</c>. In order: a bad <c>next</c> is
    ///     400; no live link is 410; the owner's own browser, a cross-site navigation or no site user is 409. Else the link is
    ///     used in one write and a read-only session cookie ending at the link's expiry is issued, never re-issued.
    /// </summary>
    private static void MapSigninLink(IEndpointRouteBuilder app, SiteOptions options)
    {
        app.MapGet(ReadOnlySession.RedeemPath, async (HttpContext http, string? token, string? next, ISiteService site,
            ISiteChangeContext changes,
            SignInManager<SiteUser> signIn, CancellationToken ct) =>
        {
            // everything the request itself can get wrong is answered before the link is touched
            if (!LinkTarget(next))
                return Results.BadRequest(new { error = "next-not-a-site-path" });
            // the token before anything about the asker: a request with no token, or one that is no live link, is answered the same
            // whoever sends it - it learns nothing about who is signed in here
            if (token is null || await site.SigninLinkLiveUntilAsync(token, ct).ConfigureAwait(false) is not { } until)
                return SigninLinkGone(http.Request, options);
            // the redeem would replace the owner's cookie. A link followed from another site arrives without it (SameSite=Strict),
            // so the browser's own cross-site mark is checked too; a client that sends none has no owner cookie to lose
            if (FollowedFromAnotherSite(http.Request) ||
                (http.User.Identity?.IsAuthenticated == true && !ReadOnlySession.Is(http.User)))
                return Results.Text(OwnerSignedIn, "text/plain", Encoding.UTF8,
                    StatusCodes.Status409Conflict);
            if (await site.UserAsync(ct).ConfigureAwait(false) is not { } user)
                return SigninLinkRefused(http.Request, options, StatusCodes.Status409Conflict, "no-site-user",
                    "aghub site enroll");
            var session = ReadOnlySession.SessionPrefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
            // cookie first, link last: a sign-in that fails spends nothing; a cookie whose redeem did not happen names an unknown
            // session, which ReadOnlySession refuses
            await signIn.SignInWithClaimsAsync(user, new AuthenticationProperties
            {
                IsPersistent = false, ExpiresUtc = until, AllowRefresh = false
            }, ReadOnlySession.Claims(session, until)).ConfigureAwait(false);
            var redeemed = false;
            try
            {
                redeemed = await site
                        .RedeemSigninLinkAsync(token, session, changes.Current with { Session = $"site:{session}" }, ct)
                        .ConfigureAwait(false)
                    is not null;
            }
            finally
            {
                if (!redeemed)
                    http.Response.Headers.Remove("Set-Cookie");
            }

            // used by another request between the read and the write
            return redeemed ? Results.Redirect(next ?? "/tasks") : SigninLinkGone(http.Request, options);
        }).WithMetadata(new TcpOnly());
    }

    /// <summary>
    ///     True when the browser says the navigation came from another site (<c>Sec-Fetch-Site: cross-site</c>); a request
    ///     typed, pasted or bookmarked says <c>none</c>, the site's own pages <c>same-origin</c>, another localhost port
    ///     <c>same-site</c>.
    /// </summary>
    private static bool FollowedFromAnotherSite(HttpRequest request)
    {
        return request.Headers["Sec-Fetch-Site"]
            .Any(value => string.Equals(value, "cross-site", StringComparison.OrdinalIgnoreCase));
    }

    private static IResult SigninLinkGone(HttpRequest request, SiteOptions options)
    {
        return SigninLinkRefused(request, options, StatusCodes.Status410Gone, "link-used-or-expired",
            "aghub site signin-link");
    }

    /// <summary>
    ///     A refused link, one status for every client: a browser gets the site's page with the reason in a <c>meta</c>
    ///     the page shows in words, any other client the JSON. Both reasons are constants of this file. Neither is stored: a
    ///     browser may keep a 410, and the address holds the token.
    /// </summary>
    private static IResult SigninLinkRefused(HttpRequest request, SiteOptions options, int status, string error,
        string command)
    {
        request.HttpContext.Response.Headers.CacheControl = "no-store";
        var index = Path.Combine(options.WebRoot, "index.html");
        if (!WantsPage(request) || !File.Exists(index))
            return Results.Json(new { error, command }, statusCode: status);
        const string Title = "<title>";
        var page = File.ReadAllText(index)
            .Replace(Title, $"<meta name=\"signin-link-refused\" content=\"{error}\">{Title}", StringComparison.Ordinal);
        return Results.Content(page, MediaTypeNames.Text.Html, Encoding.UTF8, status);
    }

    /// <summary>A browser's navigation names <c>text/html</c>; a client that names JSON, or nothing, is no browser.</summary>
    private static bool WantsPage(HttpRequest request)
    {
        var accept = request.GetTypedHeaders().Accept;
        return accept.Any(a => a.MediaType.Equals(MediaTypeNames.Text.Html, StringComparison.OrdinalIgnoreCase)) &&
               !accept.Any(a =>
                   a.MediaType.Equals(MediaTypeNames.Application.Json, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     A <c>next</c> a redeemed link may redirect to: none, or a path of this site (<see cref="ReturnPath" />) of
    ///     printable
    ///     ASCII only - a Location header carries nothing else, and the redirect must not fail once the link is spent.
    /// </summary>
    internal static bool LinkTarget(string? next)
    {
        return next is null || (string.Equals(ReturnPath(next), next, StringComparison.Ordinal) &&
                                next.All(c => c is >= ' ' and <= '~'));
    }

    private static IResult LinkGone()
    {
        return Results.Json(new { error = "link-used-or-expired", command = "aghub site enroll" },
            statusCode: StatusCodes.Status410Gone);
    }

}
