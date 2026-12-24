namespace AgentsHub.Install.FirstInstall;

/// <summary>Probes the site with the settings the service runs with; a site that does not answer fails the step.</summary>
internal static class SiteStep
{
    public static FirstInstallStep Step { get; } = new("site", FirstInstallStep.Nothing, ProbeAsync);

    private static async Task<string?> ProbeAsync(FirstInstallRun run, CancellationToken ct)
    {
        var result = await run.Request.Site.ProbeAsync(run.Request.Plan.NewSettings, ct).ConfigureAwait(false);
        if (!result.Healthy)
            return result.Line;
        run.Lines.Add($"[site] {result.Line}");
        return null;
    }
}
