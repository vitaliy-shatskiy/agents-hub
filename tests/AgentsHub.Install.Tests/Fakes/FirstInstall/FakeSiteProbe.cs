using AgentsHub.Install.FirstInstall;

namespace AgentsHub.Install.Tests.Fakes.FirstInstall;

/// <summary>Logged as <c>site probe</c>: healthy unless a test fails the call.</summary>
internal sealed class FakeSiteProbe(CallLog log) : ISiteProbe
{
    public Task<SiteProbeResult> ProbeAsync(IReadOnlyList<string> settings, CancellationToken ct)
    {
        log.Read("site probe");
        return Task.FromResult(new SiteProbeResult(true, "healthz: http://127.0.0.1:18960/healthz 200"));
    }
}
