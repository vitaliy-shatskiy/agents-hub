using AgentsHub.Install.Grants;

namespace AgentsHub.Install.Upgrade;

/// <summary>The upgrade's feature steps, in the order <see cref="HubUpgrade" /> calls them.</summary>
public interface IUpgradeSteps
{
    /// <summary>A switches-only run publishes nothing and names the live image.</summary>
    Task<PublishStep> PublishAsync(CancellationToken ct);

    /// <summary>The grants stay after a rollback.</summary>
    Task<StepResult> GrantsAsync(InstallLog log, CancellationToken ct);

    /// <summary>After the open.</summary>
    Task<StepResult> SiteAsync(HubRegistration next, CancellationToken ct);

    /// <summary>After the open; null when git is not configured or Memory is off.</summary>
    Task<StepResult?> GitAsync(HubRegistration next, CancellationToken ct);

    /// <summary>Why <c>bin\current\cli</c> must not go on PATH; null when it may.</summary>
    string? CliPathProblem(string versionDir);
}
