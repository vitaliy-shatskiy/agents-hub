using System.Net;
using System.Security.Claims;
using AgentsHub.Core.Embedding;
using AgentsHub.Core.Graphql;
using AgentsHub.Search.Embeddings;
using AgentsHub.Site;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.FileProviders;

namespace AgentsHub.Core;

public static partial class SiteHosting
{
    /// <summary>
    ///     The header every site POST carries (D110): a page of another origin cannot set it without a CORS preflight, which
    ///     the
    ///     site never answers.
    /// </summary>
    public const string SiteHeader = "X-AgentsHub-Site";

    /// <summary>The step-up action a passkey's addition needs (D129), and its subject: the passkey does not exist yet.</summary>
    public const string AddPasskeyAction = StepUpGrants.AddPasskeyAction;

    /// <inheritdoc cref="AddPasskeyAction" />
    public const string NewPasskeySubject = "new";

    /// <summary>
    ///     What a redeem in the owner's own browser, or one followed from another site, answers (409): the link is not
    ///     spent.
    /// </summary>
    private const string OwnerSignedIn =
        "This browser is signed in as the owner of this Agents Hub, or the link was followed from another site (a chat, a mail): "
        + "the link would replace the owner's session here with a read-only one.\n"
        + "Paste the link into the address bar of the agent's browser or of another browser profile, or sign out here first. The link is still unused.\n";

    /// <summary>
    ///     The Data Protection application name. Unset, it derives from the content root, a new folder per install, so every
    ///     deploy would sign every browser out.
    /// </summary>
    private const string KeysApplicationName = "AgentsHub";

    /// <summary>How often a signed-in request's security stamp is checked against the stored one.</summary>
    public static readonly TimeSpan StampCheck = TimeSpan.FromMinutes(1);

    /// <summary>
    ///     Registers <paramref name="site" /> and, with a port, the loopback listener and the passkey sign-in: Identity over
    ///     the site
    ///     user (<see cref="SiteUserStore" />), its cookie (HttpOnly, SameSite Strict, sliding 12 h, 401/403 instead of a
    ///     redirect) and the Data
    ///     Protection keys in <c>keys\</c> beside the database, protected with DPAPI for the hub's account.
    /// </summary>
    /// <exception cref="InvalidOperationException">A port is set and the web root does not exist.</exception>
    public static WebApplicationBuilder AddSiteHosting(this WebApplicationBuilder b, SiteOptions site)
    {
        ArgumentNullException.ThrowIfNull(b);
        ArgumentNullException.ThrowIfNull(site);
        b.Services.AddSingleton(site);
        // the schema is registered on every start (the export reads it without a site). Persisted operations only unless
        // Site:PersistedOnly is false; the installer writes Site__PersistedOnly=true
        b.Services.AddHubGraphql(site.PersistedOnly ?? !b.Environment.IsDevelopment(),
            Path.Combine(site.WebRoot, "persisted-operations.json"));
        b.Services.AddSingleton<HubStatusReader>();
        b.Services.AddSingleton<SiteSessions>();
        if (b.Configuration["Site:EcoFlagPath"] is { Length: > 0 } flag)
            b.Services.AddKeyedSingleton<IEcoSignal>(HubStatusReader.SiteEcoKey, (s, _) =>
            {
                var log = s.GetRequiredService<ILogger<FlagEcoSignal>>();
                return new FlagEcoSignal(Path.GetFullPath(Environment.ExpandEnvironmentVariables(flag)),
                    s.GetRequiredService<TimeProvider>(),
                    message => EcoLog.Flag(log, message));
            });
        if (site.Port == 0)
            return b;
        if (!Directory.Exists(site.WebRoot))
            throw new InvalidOperationException(
                $"Hub:SitePort is {site.Port} but the web root {site.WebRoot} does not exist");
        // HTTP/2 over cleartext needs a listener of its own: the site speaks HTTP/1.1 (WebSockets included)
        b.WebHost.ConfigureKestrel(k =>
            k.Listen(IPAddress.Loopback, site.Port, l => l.Protocols = HttpProtocols.Http1));

        b.Services.AddHttpContextAccessor();
        b.Services.AddScoped<ISiteChangeContext, SiteChangeContext>();
        b.Services.AddIdentityCore<SiteUser>().AddSignInManager().AddUserStore<SiteUserStore>();
        b.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        b.Services.AddAuthorization();
        b.Services.AddHostedService<ChangeFeed>();
        b.Services.ConfigureApplicationCookie(SiteCookie);
        b.Services.Configure<SecurityStampValidatorOptions>(StampOptions);
        b.Services.Configure<IdentityPasskeyOptions>(o =>
        {
            o.ServerDomain = "localhost";
            // exactly the site's origin: Identity's default takes the request's own host on any port
            o.ValidateOrigin = c =>
                ValueTask.FromResult(!c.CrossOrigin && string.Equals(c.Origin, site.Origin, StringComparison.Ordinal));
        });
        var keys = b.Services.AddDataProtection()
            .SetApplicationName(KeysApplicationName)
            .PersistKeysToFileSystem(
                new DirectoryInfo(Path.Combine(Path.GetDirectoryName(Program.DataPath(b.Configuration))!, "keys")));
        if (OperatingSystem.IsWindows())
            keys.ProtectKeysWithDpapi();
        return b;
    }

    /// <summary>The sign-in cookie: HttpOnly, SameSite Strict, sliding 12 h, 401/403 instead of a redirect.</summary>
    private static void SiteCookie(CookieAuthenticationOptions o)
    {
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.Path = "/";
        o.ExpireTimeSpan = TimeSpan.FromHours(12);
        o.SlidingExpiration = true;
        o.Events.OnRedirectToLogin = c => StatusAsync(c.Response, StatusCodes.Status401Unauthorized);
        o.Events.OnRedirectToAccessDenied = c => StatusAsync(c.Response, StatusCodes.Status403Forbidden);
        // a read-only agent session's cookie is written once: the stamp check would renew it past the session's end
        var validate = o.Events.OnValidatePrincipal;
        o.Events.OnValidatePrincipal = async c =>
        {
            var readOnly = ReadOnlySession.Is(c.Principal);
            await validate(c).ConfigureAwait(false);
            if (readOnly || ReadOnlySession.Is(c.Principal))
                c.ShouldRenew = false;
        };
    }

    /// <summary>The security stamp check: its interval and the claims a refreshed principal keeps.</summary>
    private static void StampOptions(SecurityStampValidatorOptions o)
    {
        // a sign-out rotates the stamp: a copy of the cookie stops working within this interval
        o.ValidationInterval = StampCheck;
        // the security stamp check rebuilds the principal: the sign-in session id and the passkey it signed in with ride along
        o.OnRefreshingPrincipal = c =>
        {
            if (c.NewPrincipal?.Identity is ClaimsIdentity identity)
                // the read-only marks too: a refresh that dropped them would turn an agent's read-only session into the owner's
                foreach (var type in (string[])
                         [
                             SiteChangeContext.SessionClaim, SiteChangeContext.CredentialClaim,
                             ReadOnlySession.AccessClaim,
                             ReadOnlySession.UntilClaim
                         ])
                    if (c.CurrentPrincipal?.FindFirst(type) is { } claim)
                        identity.AddClaim(new Claim(type, claim.Value));
            return Task.CompletedTask;
        };
    }

    /// <summary>
    ///     With a port, first on every TCP request: the browser guard (<see cref="SiteBrowserGuard" />), the security headers
    ///     (another localhost port is the same site and must not frame this one), then a page GET on <c>127.0.0.1</c>
    ///     redirected to <c>localhost</c> (WebAuthn has no relying party id for an IP address).
    /// </summary>
    public static IApplicationBuilder UseSiteHeaders(this IApplicationBuilder app, SiteOptions site)
    {
        ArgumentNullException.ThrowIfNull(site);
        if (site.Port == 0)
            return app;
        return app.Use(async (ctx, next) =>
        {
            if (OverPipe(ctx))
            {
                await next(ctx);
                return;
            }

            var headers = ctx.Response.Headers;
            if (SiteBrowserGuard.Refusal(ctx.Request, site) is { } refused)
            {
                ctx.Response.StatusCode = refused;
                return;
            }

            headers.ContentSecurityPolicy = "default-src 'self'; connect-src 'self'; frame-ancestors 'none'";
            headers.XFrameOptions = "DENY";
            var path = ctx.Request.Path;
            if ((HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method)) &&
                string.Equals(ctx.Request.Host.Host, "127.0.0.1", StringComparison.Ordinal)
                && !Api(path) && !path.StartsWithSegments("/healthz", StringComparison.OrdinalIgnoreCase)
                && !path.StartsWithSegments("/assets", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Response.StatusCode = StatusCodes.Status308PermanentRedirect;
                headers.Location = site.Origin + path + ctx.Request.QueryString;
                return;
            }

            await next(ctx);
        });
    }

    /// <summary>
    ///     The site's static files, before routing (the single-page fallback matches every path), over TCP only; nothing
    ///     without a
    ///     port.
    /// </summary>
    public static IApplicationBuilder UseSiteFiles(this IApplicationBuilder app, SiteOptions site)
    {
        ArgumentNullException.ThrowIfNull(site);
        return site.Port == 0
            ? app
            : app.UseWhen(ctx => !OverPipe(ctx),
                b => b.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(site.WebRoot) }));
    }

    /// <summary>
    ///     With a port, after the transport gate and in this order: origin check on <c>/graphql</c> and <c>/auth/*</c>
    ///     (WebSockets included), the sign-in cookie, the site header on every POST (after authentication, so anonymous with
    ///     the header is 401, without it 403), then authorization.
    /// </summary>
    public static IApplicationBuilder UseSiteAuthentication(this IApplicationBuilder app, SiteOptions site)
    {
        ArgumentNullException.ThrowIfNull(site);
        if (site.Port == 0)
            return app;
        // the subscriptions' socket: its handshake passes the origin check and the authorization below like any request
        app.UseWebSockets();
        app.Use(async (ctx, next) =>
        {
            if (Api(ctx.Request.Path) && !SiteBrowserGuard.OwnOrigin(ctx.Request.Headers.Origin, site))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next(ctx);
        });
        app.UseAuthentication();
        app.Use(async (ctx, next) =>
        {
            if (HttpMethods.IsPost(ctx.Request.Method) && Api(ctx.Request.Path) &&
                ctx.Request.Headers[SiteHeader] != "1")
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next(ctx);
        });
        app.UseReadOnlyGate();
        return app.UseAuthorization();
    }

    /// <summary>The paths the origin and header checks guard: <c>/graphql</c> and <c>/auth/*</c>.</summary>
    private static bool Api(PathString path)
    {
        return path.StartsWithSegments("/graphql", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWithSegments("/auth", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Whether a path whose last segment holds a dot is a page of the site, served the single page, and not a file that is
    ///     missing (404: a stale asset link must fail, never read as a page): a path of two segments or more that is not under
    ///     <c>/assets</c> (the build's files), <c>/graphql</c>, <c>/auth</c>, <c>/signin-link</c> or <c>/healthz</c>. A dotted
    ///     name directly
    ///     under the root (<c>/theme.js</c>, <c>/favicon.ico</c>) is a file's.
    /// </summary>
    internal static bool PagePath(PathString path)
    {
        return path.Value is { } value && value.AsSpan().Trim('/').Contains('/')
                                       && !Api(path) && !path.StartsWithSegments("/assets",
                                           StringComparison.OrdinalIgnoreCase)
                                       && !path.StartsWithSegments("/signin-link", StringComparison.OrdinalIgnoreCase)
                                       && !path.StartsWithSegments("/healthz", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Where a sign-in returns (D122): <paramref name="asked" /> when it is a path of this site (one leading <c>/</c>, no
    ///     scheme,
    ///     no host, no control character), otherwise <c>/tasks</c> - never an open redirect.
    /// </summary>
    internal static string ReturnPath(string? asked)
    {
        return asked is ['/', ..] && (asked.Length == 1 || asked[1] is not ('/' or '\\')) && !asked.Any(char.IsControl)
            ? asked
            : "/tasks";
    }

    /// <summary>
    ///     The site's endpoints, all TCP only: <c>/healthz</c> and, with a port, the enrolment endpoints and the single page
    ///     for every
    ///     other page path.
    /// </summary>
    public static IEndpointRouteBuilder MapSite(this IEndpointRouteBuilder app, SiteOptions site)
    {
        ArgumentNullException.ThrowIfNull(site);
        app.MapGet("/healthz", () => "ok").WithMetadata(new TcpOnly());
        if (site.Port == 0)
            return app;
        var files = new StaticFileOptions { FileProvider = new PhysicalFileProvider(site.WebRoot) };
        app.MapFallbackToFile("index.html", files).WithMetadata(new TcpOnly());
        // the fallback leaves out a path whose last segment holds a dot (it reads as a file name): site pages with one get the
        // single page too
        var page = app.CreateApplicationBuilder();
        page.Use(next => ctx =>
        {
            // whatever was asked, the one file served is the page: no path of the request reaches the file provider
            ctx.Request.Path = "/index.html";
            ctx.SetEndpoint(null);
            return next(ctx);
        });
        page.UseStaticFiles(files);
        var single = page.Build();
        app.MapFallback("{*path:file}", ctx =>
            {
                if (PagePath(ctx.Request.Path))
                    return single(ctx);
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            })
            .WithMetadata(new HttpMethodMetadata([HttpMethods.Get, HttpMethods.Head]), new TcpOnly());
        MapEnroll(app.MapGroup("/auth/enroll").WithMetadata(new TcpOnly()));
        MapSignIn(app.MapGroup("/auth").WithMetadata(new TcpOnly()));
        MapSigninLink(app, site);
        // queries and mutations by POST only: no GET queries, no schema download, no IDE
        app.MapGraphQL().WithOptions(o =>
            {
                o.EnableGetRequests = false;
                o.EnableSchemaRequests = false;
                o.Tool.Enable = false;
            })
            .RequireAuthorization().WithMetadata(new TcpOnly());
        return app;
    }

    /// <summary>
    ///     gRPC answers on the pipe only and the site on TCP only: an endpoint reached over the other transport is 404, so a
    ///     process that can open the port reaches nothing gRPC serves, and the pipe's ACL keeps guarding gRPC (D110). An
    ///     endpoint with
    ///     neither marker is 404 on both, and a pipe request that matches no endpoint is 404 too.
    /// </summary>
    public static IApplicationBuilder UseTransportGate(this IApplicationBuilder app)
    {
        return app.Use(async (ctx, next) =>
        {
            if (!Reachable(ctx.GetEndpoint(), OverPipe(ctx)))
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await next(ctx);
        });
    }

    /// <summary>Whether <paramref name="endpoint" /> answers over this transport (<see cref="UseTransportGate" />).</summary>
    private static bool Reachable(Endpoint? endpoint, bool overPipe)
    {
        if (endpoint is null)
            return !overPipe;
        return overPipe
            ? endpoint.Metadata.GetMetadata<PipeOnly>() is not null
            : endpoint.Metadata.GetMetadata<TcpOnly>() is not null;
    }

    private static Task StatusAsync(HttpResponse response, int status)
    {
        response.StatusCode = status;
        return Task.CompletedTask;
    }

    internal static bool OverPipe(HttpContext ctx)
    {
        return ctx.Features.Get<IConnectionNamedPipeFeature>() is not null;
    }
}
