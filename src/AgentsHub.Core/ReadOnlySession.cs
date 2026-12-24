using System.Globalization;
using System.Security.Claims;
using AgentsHub.Site;
using HotChocolate;
using HotChocolate.Execution;
using HotChocolate.Execution.Configuration;
using HotChocolate.Language;
using Microsoft.AspNetCore.Identity;

namespace AgentsHub.Core;

/// <summary>
///     The read-only agent session: a site session opened by a one-time link from <c>aghub site signin-link</c>, marked
///     by claims (<see cref="AccessClaim" />, <see cref="UntilClaim" />), never by the client. It may change nothing:
///     <see cref="Refuses" /> decides for every HTTP request and <see cref="RefusesOperation" /> for every GraphQL
///     operation; reads, subscriptions and its own sign-out pass. Nothing of it outlives its end.
/// </summary>
public static class ReadOnlySession
{
    /// <summary>The claim that carries the session's access; <see cref="ReadOnlyAccess" /> is the only value.</summary>
    public const string AccessClaim = "agentshub:site-access";

    public const string ReadOnlyAccess = "read-only";

    /// <summary>The claim that carries the session's end, unix milliseconds.</summary>
    public const string UntilClaim = "agentshub:site-until";

    /// <summary>The GraphQL error code of a refused write, and the <c>error</c> of a refused HTTP request.</summary>
    public const string Code = "READ_ONLY";

    public const string Message =
        "Read-only agent session: nothing can be changed here. Sign in with a passkey to edit.";

    /// <summary>The site path that redeems a link: <c>GET /signin-link?token=...&amp;next=...</c>.</summary>
    public const string RedeemPath = "/signin-link";

    /// <summary>The prefix of a read-only session's sign-in session id (<see cref="SiteChangeContext.SessionClaim" />).</summary>
    public const string SessionPrefix = "agent-";

    /// <summary>The GraphQL error code of a site request no signed-in user stands behind.</summary>
    public const string NoUserCode = "AUTH_NOT_AUTHENTICATED";

    public static bool Is(ClaimsPrincipal? user)
    {
        return user?.HasClaim(AccessClaim, ReadOnlyAccess) == true;
    }

    /// <summary>
    ///     When the read-only session of <paramref name="user" /> ends; null for any other principal or a claim that is
    ///     no instant.
    /// </summary>
    public static DateTimeOffset? Until(ClaimsPrincipal? user)
    {
        return Is(user) && long.TryParse(user!.FindFirst(UntilClaim)?.Value, NumberStyles.None,
            CultureInfo.InvariantCulture, out var ms)
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms)
            : null;
    }

    public static Claim[] Claims(string session, DateTimeOffset until)
    {
        return
        [
            new(SiteChangeContext.SessionClaim, session), new(AccessClaim, ReadOnlyAccess),
            new(UntilClaim, until.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture))
        ];
    }

    /// <summary>
    ///     The HTTP rule, for every site request after the sign-in cookie is read: null lets the request on; otherwise the
    ///     status that
    ///     refuses it. A read-only session past its end, signed out, or unknown to the hub is 401 on the API; a read-only
    ///     session's request that is not a GET, HEAD or OPTIONS
    ///     is 403 - except its sign-out and <c>/graphql</c>, whose operations <see cref="RefusesOperation" /> decides. Any
    ///     other principal: null.
    /// </summary>
    /// <param name="liveUntil">
    ///     The stored end of the user's read-only session while it is live (<c>ISiteService.SigninSessionLiveUntilAsync</c>);
    ///     null once it signed out, ended, or was never opened by a link.
    /// </param>
    public static int? Refuses(ClaimsPrincipal? user, string method, PathString path, DateTimeOffset now,
        DateTimeOffset? liveUntil)
    {
        ArgumentNullException.ThrowIfNull(method);
        if (!Is(user))
            return null;
        var api = path.StartsWithSegments("/graphql", StringComparison.OrdinalIgnoreCase) ||
                  path.StartsWithSegments("/auth", StringComparison.OrdinalIgnoreCase);
        if (api && (Until(user) is not { } until || until <= now || liveUntil is not { } stored || stored <= now))
            return StatusCodes.Status401Unauthorized;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
            return null;
        if (path.Equals("/auth/signout", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/graphql", StringComparison.OrdinalIgnoreCase))
            return null;
        return StatusCodes.Status403Forbidden;
    }

    /// <summary>
    ///     The GraphQL rule: true when <paramref name="user" /> is a read-only session and the document holds a mutation (or
    ///     no
    ///     document could be read: closed).
    /// </summary>
    public static bool RefusesOperation(ClaimsPrincipal? user, DocumentNode? document)
    {
        return Is(user) && (document is null || document.Definitions.OfType<OperationDefinitionNode>().Any(o =>
            o.Operation != OperationType.Query
            && o.Operation != OperationType.Subscription));
    }

    /// <summary>
    ///     The site's HTTP choke point (<see cref="Refuses" />), placed after the
    ///     authentication and before the endpoints' authorization.
    /// </summary>
    public static IApplicationBuilder UseReadOnlyGate(this IApplicationBuilder app)
    {
        return app.Use(async (ctx, next) =>
        {
            var session = Is(ctx.User) ? SiteHosting.Session(ctx.User) : null;
            // registered before the session lookup: an end that lands from here on aborts this request, over any transport, and an
            // earlier end is what the lookup reads
            using var held = session is null
                ? null
                : ctx.RequestServices.GetRequiredService<SiteSessions>().Hold(session, ctx.Abort, ctx);
            var live = session is null ? null : await LiveUntilAsync(ctx, session);
            var now = ctx.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
            switch (Refuses(ctx.User, ctx.Request.Method, ctx.Request.Path, now, live))
            {
                case null when held is not null && live is { } stored && Until(ctx.User) is { } until:
                    held.EndAt(stored < until ? stored : until);
                    await next(ctx);
                    return;
                case null when held is not null:
                    // an ended session outside the API is served like any signed-out browser
                    held.Dispose();
                    ctx.User = new ClaimsPrincipal(new ClaimsIdentity());
                    await next(ctx);
                    return;
                case null:
                    await next(ctx);
                    return;
                case StatusCodes.Status401Unauthorized:
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                case var status:
                    ctx.Response.StatusCode = status.Value;
                    await ctx.Response.WriteAsJsonAsync(new { error = Code, message = Message });
                    return;
            }
        });
    }

    /// <summary>
    ///     The stored end of the read-only session while it is live: its link row says so and the cookie's security stamp is
    ///     still the user's, so any stamp rotation ends it on its next request.
    /// </summary>
    private static async Task<DateTimeOffset?> LiveUntilAsync(HttpContext ctx, string session)
    {
        var services = ctx.RequestServices;
        var until = await services.GetRequiredService<ISiteService>()
            .SigninSessionLiveUntilAsync(session, ctx.RequestAborted).ConfigureAwait(false);
        return until is not null
               && await services.GetRequiredService<SignInManager<SiteUser>>().ValidateSecurityStampAsync(ctx.User)
                   .ConfigureAwait(false) is not null
            ? until
            : null;
    }

    /// <summary>The GraphQL choke point: after the document is read, before it is validated or run, over HTTP and WebSocket.</summary>
    public static IRequestExecutorBuilder AddReadOnlyGate(this IRequestExecutorBuilder builder)
    {
        return builder.UseRequest(next => async context =>
        {
            var state = context.Features.Get<UserState>();
            var http = context.RequestServices.GetService<IHttpContextAccessor>()?.HttpContext;
            // over the site: a user was handed to the executor, or an HTTP request of the site's listener runs (the pipe serves no GraphQL)
            var overSite = state is not null || (http is not null && !SiteHosting.OverPipe(http));
            if (RefusesRequest([state?.User, http?.User], overSite, context.OperationDocumentInfo.Document))
            {
                var readOnly = Is(state?.User) || Is(http?.User);
                context.Result = OperationResult.FromError(ErrorBuilder.New()
                    .SetMessage(readOnly ? Message : "no signed-in user: sign in again")
                    .SetCode(readOnly ? Code : NoUserCode).Build());
                return;
            }

            await next(context).ConfigureAwait(false);
        }, "AgentsHub.ReadOnlySession", after: WellKnownRequestMiddleware.DocumentParserMiddleware);
    }

    /// <summary>
    ///     Refused when <see cref="RefusesOperation" /> refuses any principal of the request, and (closed) when it came over
    ///     the site with no signed-in principal. The hub's own use of the executor passes.
    /// </summary>
    public static bool RefusesRequest(IEnumerable<ClaimsPrincipal?> users, bool overSite, DocumentNode? document)
    {
        ArgumentNullException.ThrowIfNull(users);
        var known = users.Where(u => u is not null).ToList();
        return (overSite && !known.Exists(u => u!.Identity?.IsAuthenticated == true)) ||
               known.Exists(u => RefusesOperation(u, document));
    }
}