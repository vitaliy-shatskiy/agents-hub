using System.Collections.Frozen;
using Microsoft.Extensions.Primitives;

namespace AgentsHub.Core;

/// <summary>
///     The site's browser guard, first on every TCP request: a foreign Host is 421 (DNS rebinding), a state-changing
///     method without the site's own <c>Origin</c> is 403 (CSRF).
/// </summary>
internal static class SiteBrowserGuard
{
    /// <summary>The names the site answers to: the browser's <c>localhost</c> and the loopback addresses the installer probes.</summary>
    private static readonly FrozenSet<string> OwnHostNames =
        FrozenSet.Create(StringComparer.OrdinalIgnoreCase, "localhost", "127.0.0.1", "[::1]");

    /// <summary>
    ///     The status refusing <paramref name="request" />, or null when the guard lets it through. Malformed headers are
    ///     refused.
    /// </summary>
    public static int? Refusal(HttpRequest request, SiteOptions site)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(site);
        if (!OwnHost(request.Host, site.Port))
            return StatusCodes.Status421MisdirectedRequest;
        if (ChangesState(request.Method) && !OwnOrigin(request.Headers.Origin, site))
            return StatusCodes.Status403Forbidden;
        return null;
    }

    /// <summary>True for exactly one of the site's own names at <paramref name="port" />; no port, or another, is foreign.</summary>
    public static bool OwnHost(HostString host, int port)
    {
        return host.HasValue && host.Port == port && OwnHostNames.Contains(host.Host);
    }

    /// <summary>True for exactly one <c>Origin</c> value equal to the site's origin (a browser serialises it lowercase).</summary>
    public static bool OwnOrigin(StringValues origin, SiteOptions site)
    {
        ArgumentNullException.ThrowIfNull(site);
        return origin.Count == 1 && string.Equals(origin[0], site.Origin, StringComparison.Ordinal);
    }

    /// <summary>Every method but the safe ones (GET, HEAD, OPTIONS, TRACE) may change state.</summary>
    private static bool ChangesState(string method)
    {
        return !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method) ||
                 HttpMethods.IsTrace(method));
    }
}
