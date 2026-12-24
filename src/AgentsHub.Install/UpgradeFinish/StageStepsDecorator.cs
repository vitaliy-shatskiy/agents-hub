using AgentsHub.Install.Grants;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.UpgradeFinish;

/// <summary>
///     Keeps the registration the swap goes to; a switches-only run builds nothing and names the installed image on the new
///     settings.
/// </summary>
/// <remarks>Pattern: Decorator.</remarks>
internal sealed class StageStepsDecorator(IUpgradeSteps inner, HubRegistration? installed) : IUpgradeSteps
{
    /// <summary>Null until the publish step ran, or when it made none.</summary>
    public HubRegistration? Next { get; private set; }

    public async Task<PublishStep> PublishAsync(CancellationToken ct)
    {
        var step = installed is null
            ? await inner.PublishAsync(ct).ConfigureAwait(false)
            : new PublishStep(installed, [$"no build: the service restarts the installed image {installed.BinPath} on the new settings"]);
        Next = step.Next;
        return step;
    }

    public Task<StepResult> GrantsAsync(InstallLog log, CancellationToken ct)
    {
        return inner.GrantsAsync(log, ct);
    }

    public Task<StepResult> SiteAsync(HubRegistration next, CancellationToken ct)
    {
        return inner.SiteAsync(next, ct);
    }

    public Task<StepResult?> GitAsync(HubRegistration next, CancellationToken ct)
    {
        return inner.GitAsync(next, ct);
    }

    public string? CliPathProblem(string versionDir)
    {
        return inner.CliPathProblem(versionDir);
    }
}
