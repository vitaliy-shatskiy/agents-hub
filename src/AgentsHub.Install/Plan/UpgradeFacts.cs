namespace AgentsHub.Install.Plan;

/// <summary>What the upgrade preflight read and decided, for the dry-run text and the apply steps.</summary>
/// <param name="LiveCli">The CLI beside the service; null when there is none (blocked).</param>
/// <param name="LiveBackupDir">The registered backup directory, full; null when none is registered (blocked).</param>
public sealed record UpgradeFacts(
    string LiveExe,
    string LiveDir,
    string LiveVersion,
    string? LiveCli,
    string? LiveBackupDir,
    string Journal,
    InstallMode Mode,
    GrantPlan Grants,
    IReadOnlyList<string> Blocked);
