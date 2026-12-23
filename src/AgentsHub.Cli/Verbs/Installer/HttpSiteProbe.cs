using System.Globalization;
using System.Net;
using AgentsHub.Install.FirstInstall;
using AgentsHub.Install.Settings;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary>
///     The site probe after a start: off without <c>Hub__SitePort</c>, else loopback <c>/healthz</c> must answer 200 with
///     <c>ok</c> within 30 s; no proxy, no redirect.
/// </summary>
/// <param name="handler">Makes the handler of one probe; the default is <see cref="NewHandler" />.</param>
public sealed class HttpSiteProbe(TimeProvider time, Func<HttpMessageHandler> handler) : ISiteProbe
{
    public HttpSiteProbe(TimeProvider time) : this(time, NewHandler)
    {
    }

    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(500);

    public static readonly TimeSpan Attempt = TimeSpan.FromSeconds(5);

    /// <summary>The loopback handler: no proxy (a proxy would resolve the target itself), no redirect, a connect within one attempt.</summary>
    public static SocketsHttpHandler NewHandler()
    {
        return new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, ConnectTimeout = Attempt };
    }

    public async Task<SiteProbeResult> ProbeAsync(IReadOnlyList<string> settings, CancellationToken ct)
    {
        var port = SettingLines.ValueOf(settings, "Hub__SitePort");
        if (port is null or "" or "0" || !int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            return new SiteProbeResult(true, "off: the registration sets no Hub__SitePort");
        var url = new Uri(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{number}/healthz"));
        using var invoker = new HttpMessageInvoker(handler(), true);
        var until = time.GetUtcNow() + Wait;
        while (true)
        {
            if (await AskAsync(invoker, url, time, ct).ConfigureAwait(false) is not { } last)
                return new SiteProbeResult(true, $"{url} answered 200 ok");
            if (time.GetUtcNow() >= until)
                return new SiteProbeResult(false, $"site healthz: {url} {last} (after {Wait.TotalSeconds:0} s)");
            await Task.Delay(Poll, time, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Null when the page answered 200 <c>ok</c>; else what it answered, or why it did not.</summary>
    private static async Task<string?> AskAsync(HttpMessageInvoker invoker, Uri url, TimeProvider time, CancellationToken ct)
    {
        // timed on the machine's clock, like the overall wait
        using var timeout = new CancellationTokenSource(Attempt, time);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var response = await invoker.SendAsync(request, attempt.Token).ConfigureAwait(false);
            var body = (await response.Content.ReadAsStringAsync(attempt.Token).ConfigureAwait(false)).Trim();
            return response.StatusCode == HttpStatusCode.OK && string.Equals(body, "ok", StringComparison.Ordinal)
                ? null
                : string.Create(CultureInfo.InvariantCulture, $"answered {(int)response.StatusCode} '{body[..Math.Min(80, body.Length)]}', not 200 'ok'");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return e.GetBaseException().Message.Trim();
        }
    }
}
