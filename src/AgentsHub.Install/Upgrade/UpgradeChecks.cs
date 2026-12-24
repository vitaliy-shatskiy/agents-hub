namespace AgentsHub.Install.Upgrade;

/// <summary>A null health is the state before the backup, where no swap may run.</summary>
internal sealed class UpgradeChecks(HubHealth? health, IUpgradeSteps steps) : ISwapChecks
{
    public Task<IReadOnlyList<string>> VerifyAsync(HubRegistration next, string swapPipe, CancellationToken ct)
    {
        return health?.VerifyAsync(next, swapPipe, ct) ??
               throw new InvalidOperationException("no verified backup and preflight: the new build cannot be verified");
    }

    public string? CliPathProblem(string versionDir)
    {
        return steps.CliPathProblem(versionDir);
    }
}
