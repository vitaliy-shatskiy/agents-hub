using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace AgentsHub.Core;

/// <summary>
///     The site's listener (D110): <c>Hub:SitePort</c> on 127.0.0.1, unset or 0 = no site (the installer writes the port);
///     a
///     swap-private start (<see cref="Program.SwapId" />) has none. <c>Hub:WebRoot</c> holds the built pages, by default
///     <c>wwwroot</c>
///     beside the executable.
/// </summary>
public sealed record SiteOptions(int Port, string WebRoot)
{
    /// <summary>The port the installer writes; the core's own default is off.</summary>
    public const int DefaultPort = 18960;

    /// <summary>The site's only origin: WebAuthn has no relying party id for an IP address, so the site is <c>localhost</c>.</summary>
    public string Origin => $"http://localhost:{Port.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The configured site port that was taken at the start: the hub then runs without the site.</summary>
    public int? BusyPort { get; init; }

    /// <summary>
    ///     Something listens on <c>[::1]</c> at the site's port: a browser's <c>localhost</c> may reach it before the
    ///     site.
    /// </summary>
    public bool Ipv6Taken { get; init; }

    /// <summary><c>Site:PersistedOnly</c>; null when unset (the environment decides).</summary>
    public bool? PersistedOnly { get; init; }

    /// <summary>A site setting that could not be read and what was taken instead; the hub starts anyway.</summary>
    public string? ConfigProblem { get; init; }

    /// <summary>
    ///     The configuration's site. A configured port that another program holds on 127.0.0.1 turns the site off
    ///     (<see cref="BusyPort" />): the pipe and the site share one server, and a port must never keep the agents' hub down.
    ///     A malformed
    ///     <c>Site:PersistedOnly</c> reads as true (<see cref="ConfigProblem" />).
    /// </summary>
    /// <exception cref="InvalidOperationException"><c>Hub:Swap</c> is not a swap id.</exception>
    public static SiteOptions From(IConfiguration c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var port = Program.SwapId(c) is null ? c.GetValue("Hub:SitePort", 0) : 0;
        var webRoot = c["Hub:WebRoot"] is { Length: > 0 } w
            ? Path.GetFullPath(Environment.ExpandEnvironmentVariables(w))
            : Path.Combine(AppContext.BaseDirectory, "wwwroot");
        var persisted = c["Site:PersistedOnly"] is { Length: > 0 } set ? set : null; // empty = unset
        bool? persistedOnly = null;
        string? problem = null;
        if (persisted is not null)
        {
            var parsed = bool.TryParse(persisted, out var value);
            persistedOnly = !parsed || value;
            if (!parsed)
                problem = $"Site:PersistedOnly is '{persisted}', not true or false: persisted operations only";
        }

        var site = port > 0 && !Free(IPAddress.Loopback, port)
            ? new SiteOptions(0, webRoot) { BusyPort = port }
            : new SiteOptions(port, webRoot);
        return site with
        {
            Ipv6Taken = site.Port > 0 && Socket.OSSupportsIPv6 && Ipv6Held(port, Free),
            PersistedOnly = persistedOnly,
            ConfigProblem = problem
        };
    }

    /// <summary>
    ///     True when something holds <c>[::1]</c>:<paramref name="port" />. Only a warning hangs on it, so it never stops the
    ///     hub: any
    ///     other socket error (no IPv6 loopback address, no IPv6 stack) reads as not taken.
    /// </summary>
    internal static bool Ipv6Held(int port, Func<IPAddress, int, bool> free)
    {
        ArgumentNullException.ThrowIfNull(free);
        try
        {
            return !free(IPAddress.IPv6Loopback, port);
        }
        catch (SocketException)
        {
            return false;
        }
    }

    /// <summary>
    ///     True when <paramref name="address" />:<paramref name="port" /> can be bound now, the way the server binds it (not
    ///     exclusive,
    ///     so a closed connection's TIME_WAIT does not count as taken). The probe does not hold the port: a program that takes
    ///     it before the
    ///     server binds - the window is the whole hub start, the migration and the queue replay included - fails the start as
    ///     before.
    /// </summary>
    private static bool Free(IPAddress address, int port)
    {
        try
        {
            using var probe = new TcpListener(address, port);
            probe.Start();
            probe.Stop();
            return true;
        }
        catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressAlreadyInUse
                                             or SocketError.AccessDenied)
        {
            return false; // in use, or reserved by Windows (an excluded port range)
        }
    }
}
