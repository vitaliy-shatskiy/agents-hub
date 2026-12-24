namespace AgentsHub.Install.FirstInstall;

/// <summary>Healthy also when the site is off by its settings.</summary>
public sealed record SiteProbeResult(bool Healthy, string Line);
