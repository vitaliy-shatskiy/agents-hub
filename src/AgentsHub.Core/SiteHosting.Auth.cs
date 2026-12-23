using System.Buffers.Text;
using System.Net.Mime;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentsHub.Site;
using AgentsHub.Storage;
using Microsoft.AspNetCore.Identity;

namespace AgentsHub.Core;

// The passkey sign-in, sign-out, step-up and add-passkey endpoints of SiteHosting.
public static partial class SiteHosting
{
    /// <summary>
    ///     The sign-in (D110, D122), sign-out and step-up (D112, D118) endpoints. The step-up verifies a fresh assertion of
    ///     the
    ///     signed-in user's passkey, then issues a grant for that action and subject.
    /// </summary>
    private static void MapSignIn(RouteGroupBuilder auth)
    {
        auth.MapPost("/signin/options", async (SignInManager<SiteUser> signIn) =>
            Results.Content(await signIn.MakePasskeyRequestOptionsAsync(null).ConfigureAwait(false),
                MediaTypeNames.Application.Json));
        auth.MapPost("/signin/complete",
            async (SignInBody body, ISiteService site, SignInManager<SiteUser> signIn, CancellationToken ct) =>
            {
                if (body.Credential is not { ValueKind: JsonValueKind.Object } credential)
                    return Results.BadRequest();
                if (await AssertAsync(signIn, credential, null).ConfigureAwait(false) is not { } passkey)
                    return Results.StatusCode(StatusCodes.Status401Unauthorized);
                await SignInAsync(signIn, site, passkey, ct).ConfigureAwait(false);
                return Results.Ok(new { returnTo = ReturnPath(body.ReturnUrl) });
            });
        auth.MapPost("/signout", async (ClaimsPrincipal user, SignInManager<SiteUser> signIn, SiteSessions sessions) =>
            await SignOutEverywhereAsync(user, signIn, sessions).ConfigureAwait(false)
                ? Results.NoContent()
                : Results.StatusCode(StatusCodes.Status500InternalServerError));
        // the ceremony is bound to its action, subject and session at the start (its challenge); the completion must name the same
        auth.MapPost("/stepup/options", async (StepUpBody body, ClaimsPrincipal user, ISiteService site,
            SignInManager<SiteUser> signIn,
            IStepUpGrants grants, CancellationToken ct) =>
        {
            if (body is not { Action.Length: > 0, Subject.Length: > 0 } ||
                !StepUpGrants.Actions.Contains(body.Action) || Session(user) is not { } session)
                return Results.BadRequest();
            var options = await signIn.MakePasskeyRequestOptionsAsync(await site.UserAsync(ct).ConfigureAwait(false))
                .ConfigureAwait(false);
            if (JsonNode.Parse(options)?["challenge"]?.GetValue<string>() is not { } challenge)
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            grants.Bind(challenge, body.Action, body.Subject, session);
            return Results.Content(options, MediaTypeNames.Application.Json);
        }).RequireAuthorization();
        auth.MapPost("/stepup/complete", StepUpCompleteAsync).RequireAuthorization();
        MapAddPasskey(auth);
    }

    /// <summary><c>/auth/stepup/complete</c>: the assertion must answer the challenge bound to this action, subject and session.</summary>
    private static async Task<IResult> StepUpCompleteAsync(StepUpBody body, ClaimsPrincipal user,
        SignInManager<SiteUser> signIn, IStepUpGrants grants)
    {
        if (body is not
            {
                Action.Length: > 0, Subject.Length: > 0,
                Credential: { ValueKind: JsonValueKind.Object } credential
            }
            || !StepUpGrants.Actions.Contains(body.Action) || Session(user) is not { } session ||
            Challenge(credential) is not { } challenge)
            return Results.BadRequest();
        if (await AssertAsync(signIn, credential, signIn.UserManager.GetUserId(user))
                .ConfigureAwait(false) is null
            || !grants.TakeBinding(challenge, body.Action, body.Subject, session))
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        return Results.Ok(new { grant = grants.Issue(body.Action, body.Subject, session) });
    }

    /// <summary>
    ///     Adding a passkey from a signed-in session (D129): <c>options</c> takes a fresh <see cref="AddPasskeyAction" />
    ///     grant (the cookie alone never adds one, D128) and binds the ceremony to this session; <c>complete</c> requires that
    ///     binding, then verifies the attestation and adds the passkey.
    /// </summary>
    private static void MapAddPasskey(RouteGroupBuilder auth)
    {
        auth.MapPost("/passkeys/options", async (PasskeyAddBody body, ClaimsPrincipal user, ISiteService site,
            SignInManager<SiteUser> signIn,
            IStepUpGrants grants, CancellationToken ct) =>
        {
            if (Session(user) is not { } session || body.Grant is not { Length: > 0 } grant
                                                 || !grants.Consume(grant, AddPasskeyAction, NewPasskeySubject,
                                                     session))
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            var owner = await site.UserAsync(ct).ConfigureAwait(false) ?? throw NotFoundException.Of("site user");
            // Identity lists the user's live passkeys as excludeCredentials
            var options = await signIn.MakePasskeyCreationOptionsAsync(new PasskeyUserEntity
            {
                Id = owner.UserHandle, Name = owner.Name, DisplayName = owner.Name
            }).ConfigureAwait(false);
            if (JsonNode.Parse(options)?["challenge"]?.GetValue<string>() is not { } challenge)
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            grants.BindCreation(challenge, session);
            return Results.Content(options, MediaTypeNames.Application.Json);
        }).RequireAuthorization();
        auth.MapPost("/passkeys/complete", AddPasskeyCompleteAsync).RequireAuthorization();
    }

    private static async Task<IResult> AddPasskeyCompleteAsync(PasskeyAddBody body, ClaimsPrincipal user,
        ISiteService site, ISiteChangeContext changes, SignInManager<SiteUser> signIn, IStepUpGrants grants,
        ILoggerFactory loggers, CancellationToken ct)
    {
        if (body.Credential is not { ValueKind: JsonValueKind.Object } credential ||
            Challenge(credential) is not { } challenge)
            return Results.BadRequest();
        // a completion without this session's options call, or from another session (D128), never reaches the attestation
        if (Session(user) is not { } session || !grants.TakeCreation(challenge, session))
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        PasskeyAttestationResult attestation;
        try
        {
            attestation = await signIn.PerformPasskeyAttestationAsync(credential.GetRawText())
                .ConfigureAwait(false);
        }
        catch (InvalidOperationException ex) when (CeremonyStateGone(ex))
        {
            // Identity keeps one ceremony state per browser: expired, or replaced by another ceremony between options and complete,
            // answers 400 with the grant and binding already spent
            return Results.BadRequest(new { error = "attestation-failed" });
        }
        catch (Exception ex)
        {
            PasskeyLog.AttestationFault(loggers.CreateLogger(typeof(SiteHosting).FullName!), ex);
            throw; // a store or read fault: a server error, nothing added
        }

        if (!attestation.Succeeded)
            return Results.BadRequest(new { error = "attestation-failed" });
        try
        {
            await site.AddOrUpdatePasskeyAsync(attestation.Passkey, changes.RpId, changes.Current, ct)
                .ConfigureAwait(false);
        }
        catch (RefusedException)
        {
            return Results.BadRequest(new
            { error = "passkey-removed" }); // a passkey removed from the site never comes back
        }

        return Results.NoContent();
    }

    /// <summary>Identity's "no creation state" faults (no ceremony underway, or the slot holds another kind); any other fault is not the caller's.</summary>
    private static bool CeremonyStateGone(InvalidOperationException ex)
    {
        return ex.Message.StartsWith("No passkey attestation is underway.", StringComparison.Ordinal)
               || ex.Message.StartsWith("Expected passkey operation 'Attestation', but got ", StringComparison.Ordinal);
    }

    /// <summary>The sign-in session id of <paramref name="user" /> (<see cref="SiteChangeContext.SessionClaim" />).</summary>
    internal static string? Session(ClaimsPrincipal user)
    {
        return user.FindFirst(SiteChangeContext.SessionClaim)?.Value;
    }

    /// <summary>
    ///     The base64url credential id of the passkey <paramref name="user" /> signed in with
    ///     (<see cref="SiteChangeContext.CredentialClaim" />); null for a cookie issued before the claim existed.
    /// </summary>
    internal static string? Credential(ClaimsPrincipal user)
    {
        return user.FindFirst(SiteChangeContext.CredentialClaim)?.Value;
    }

    /// <summary>The challenge an assertion answers, from its client data; null when the credential carries none.</summary>
    private static string? Challenge(JsonElement credential)
    {
        try
        {
            return credential.TryGetProperty("response", out var response) && response.TryGetProperty("clientDataJSON",
                                                                               out var data)
                                                                           && data.GetString() is { } encoded &&
                                                                           Base64Url.IsValid(encoded)
                ? JsonNode.Parse(Base64Url.DecodeFromChars(encoded))?["challenge"]?.GetValue<string>()
                : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null; // not client data, or a member of the wrong kind: the caller answers 400
        }
    }

    /// <summary>
    ///     Signs the browser out and, for a signed-in caller, ends every sign-in (D121): the security stamp rotates and open
    ///     streams end. An anonymous caller loses only its own cookie.
    /// </summary>
    /// <returns>False when the stamp could not be rotated: nothing is signed out.</returns>
    internal static async Task<bool> SignOutEverywhereAsync(ClaimsPrincipal user, SignInManager<SiteUser> signIn,
        SiteSessions sessions)
    {
        if (ReadOnlySession.Is(user))
        {
            // a read-only agent session ends only itself and rotates no stamp, so it never signs the owner out; the end is recorded
            // on its link and its open sockets are cut
            var services = signIn.Context.RequestServices;
            if (Session(user) is { } session)
            {
                await services.GetRequiredService<ISiteService>().EndSigninSessionAsync(session,
                    services.GetRequiredService<ISiteChangeContext>().Current,
                    signIn.Context.RequestAborted).ConfigureAwait(false);
                // after the write: a request that registers from here on reads the ended row. This request still has to answer
                sessions.End(session, signIn.Context);
            }

            await signIn.SignOutAsync().ConfigureAwait(false);
            return true;
        }

        var signedIn = user.Identity?.IsAuthenticated == true
            ? await signIn.UserManager.GetUserAsync(user).ConfigureAwait(false)
            : null;
        if (signedIn is not null && !(await signIn.UserManager.UpdateSecurityStampAsync(signedIn).ConfigureAwait(false))
                .Succeeded)
            return false;
        await signIn.SignOutAsync().ConfigureAwait(false);
        if (signedIn is not null)
            // the rotation ended every session: no grant or started ceremony of any of them may outlive it
            signIn.Context.RequestServices.GetRequiredService<IStepUpGrants>().Clear();
        return true;
    }

    /// <summary>
    ///     Verifies a passkey assertion against the ceremony's state and, with <paramref name="userId" />, that it is that
    ///     user's;
    ///     stores the passkey's new sign count.
    /// </summary>
    /// <returns>The credential id of the passkey that answered; null when the assertion failed.</returns>
    private static async Task<byte[]?> AssertAsync(SignInManager<SiteUser> signIn, JsonElement credential,
        string? userId)
    {
        var result = await signIn.PerformPasskeyAssertionAsync(credential.GetRawText()).ConfigureAwait(false);
        if (!result.Succeeded ||
            (userId is not null && !string.Equals(result.User.UserHandle, userId, StringComparison.Ordinal)))
            return null;
        return (await signIn.UserManager.AddOrUpdatePasskeyAsync(result.User, result.Passkey).ConfigureAwait(false))
            .Succeeded
                ? result.Passkey.CredentialId
                : null;
    }


    /// <summary>
    ///     Signs the site user in with a new sign-in session id (<see cref="SiteChangeContext.SessionClaim" />) and the
    ///     passkey it
    ///     signed in with (<see cref="SiteChangeContext.CredentialClaim" />, base64url).
    /// </summary>
    private static async Task SignInAsync(SignInManager<SiteUser> signIn, ISiteService site, byte[] credentialId,
        CancellationToken ct)
    {
        var user = await site.UserAsync(ct).ConfigureAwait(false) ?? throw NotFoundException.Of("site user");
        var session = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        await signIn.SignInWithClaimsAsync(user, false,
            [
                new Claim(SiteChangeContext.SessionClaim, session),
                new Claim(SiteChangeContext.CredentialClaim, Base64Url.EncodeToString(credentialId))
            ])
            .ConfigureAwait(false);
    }

}
