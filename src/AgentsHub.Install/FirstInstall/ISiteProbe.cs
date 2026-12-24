namespace AgentsHub.Install.FirstInstall;

/// <summary>The site's health probe after the start; off without <c>Hub__SitePort</c>.</summary>
public interface ISiteProbe
{
    Task<SiteProbeResult> ProbeAsync(IReadOnlyList<string> settings, CancellationToken ct);
}
