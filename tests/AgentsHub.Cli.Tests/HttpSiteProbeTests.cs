using System.Net;
using AgentsHub.Cli.Verbs.Installer;
using AgentsHub.Install.FirstInstall;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary>The site probe after a start: 30 s overall, 5 s per request, 500 ms between tries, on a fake handler and clock.</summary>
public sealed class HttpSiteProbeTests
{
    /// <summary>Ticks a probe may take before the drive calls it hung: 30 s are 60 polls, the rest is slack for a lagging continuation.</summary>
    private const int MaxTicks = 2000;

    private static readonly string[] Settings = [@"Hub__DataPath=C:\ProgramData\AgentsHub\data\hub.db", "Hub__SitePort=18960"];

    private readonly CountingClock _time = new(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Probe_NoSitePort_OffWithoutARequest()
    {
        using var handler = new AnsweringHandler(_ => throw new InvalidOperationException("no request may be sent"));

        var result = await new HttpSiteProbe(_time, () => handler).ProbeAsync([@"Hub__DataPath=C:\d\data\hub.db", "Hub__SitePort=0"],
            TestContext.Current.CancellationToken);

        Assert.True(result.Healthy);
        Assert.StartsWith("off:", result.Line, StringComparison.Ordinal);
        Assert.Equal(0, handler.Requests);
    }

    [Fact]
    public async Task Probe_Answers200Ok_HealthyAfterOneGetOfTheLoopbackHealthz()
    {
        using var handler = new AnsweringHandler(_ => Answer(HttpStatusCode.OK, "ok\n"));

        var result = await DriveAsync(new HttpSiteProbe(_time, () => handler));

        Assert.True(result.Healthy, result.Line);
        Assert.Equal(1, handler.Requests);
        Assert.Equal(HttpMethod.Get, handler.Last!.Method);
        Assert.Equal(new Uri("http://127.0.0.1:18960/healthz"), handler.Last.RequestUri);
    }

    [Fact]
    public async Task Probe_NeverOk_FailsAfter30sOfPollsNamingTheLastAnswer()
    {
        using var handler = new AnsweringHandler(_ => Answer(HttpStatusCode.OK, "starting"));
        var start = _time.GetUtcNow();

        var result = await DriveAsync(new HttpSiteProbe(_time, () => handler));

        Assert.False(result.Healthy);
        Assert.Contains("answered 200 'starting', not 200 'ok'", result.Line, StringComparison.Ordinal);
        Assert.Contains("(after 30 s)", result.Line, StringComparison.Ordinal);
        var elapsed = _time.GetUtcNow() - start;
        Assert.True(elapsed >= HttpSiteProbe.Wait, $"gave up after {elapsed}");
        Assert.InRange(handler.Requests, 2, (int)(HttpSiteProbe.Wait / HttpSiteProbe.Poll) + 1);
    }

    [Fact]
    public async Task Probe_RequestNeverAnswers_EachTryEndsAfter5sOnTheClock()
    {
        using var handler = new AnsweringHandler(null);
        var start = _time.GetUtcNow();

        var result = await DriveAsync(new HttpSiteProbe(_time, () => handler));

        Assert.False(result.Healthy);
        var elapsed = _time.GetUtcNow() - start;
        Assert.True(elapsed >= HttpSiteProbe.Wait, $"gave up after {elapsed}");
        // a hung try ends only when 5 s passed on the fake clock, and is retried until the 30 s are spent
        Assert.InRange(handler.Requests, 2, (int)(HttpSiteProbe.Wait / (HttpSiteProbe.Attempt + HttpSiteProbe.Poll)) + 1);
    }

    [Fact]
    public void NewHandler_NoProxyNoRedirect_ConnectWithinOneTry()
    {
        using var handler = HttpSiteProbe.NewHandler();

        Assert.False(handler.UseProxy);
        Assert.False(handler.AllowAutoRedirect);
        Assert.Equal(HttpSiteProbe.Attempt, handler.ConnectTimeout);
        Assert.Equal((TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(500)),
            (HttpSiteProbe.Wait, HttpSiteProbe.Attempt, HttpSiteProbe.Poll));
    }

    private Task<SiteProbeResult> DriveAsync(HttpSiteProbe probe)
    {
        return FakeClockDrive.DriveAsync(() => probe.ProbeAsync(Settings, TestContext.Current.CancellationToken), _time, HttpSiteProbe.Poll, MaxTicks);
    }

    private static HttpResponseMessage Answer(HttpStatusCode status, string body)
    {
        return new HttpResponseMessage(status) { Content = new StringContent(body) };
    }
}

file sealed class AnsweringHandler(Func<HttpRequestMessage, HttpResponseMessage>? answer) : HttpMessageHandler
{
    private int _requests;

    public int Requests => Volatile.Read(ref _requests);

    public HttpRequestMessage? Last { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _requests);
        Last = request;
        if (answer is null)
            await Task.Delay(Timeout.Infinite, cancellationToken);
        return answer!(request);
    }
}
