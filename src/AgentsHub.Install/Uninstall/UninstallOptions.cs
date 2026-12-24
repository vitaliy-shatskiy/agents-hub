namespace AgentsHub.Install.Uninstall;

/// <summary>What <c>aghub install uninstall</c> is asked to remove.</summary>
/// <param name="DefaultDataDir">The directory a run without <c>--data-dir</c> takes once the registration is gone.</param>
/// <param name="HookJournalDir">Null when the run names none.</param>
/// <param name="RemoveAccount">Also the account, its rights, grants and profile.</param>
/// <param name="RemoveData">Also <c>&lt;DataDir&gt;</c>; a backup directory outside it is never deleted.</param>
/// <param name="KeepFlipGrants">Every flip grant, and every grant on its directory or above, stays with its record.</param>
/// <param name="Apply">Without it the run is a dry run.</param>
public sealed record UninstallOptions(
    string Account,
    string DataDir,
    string DefaultDataDir,
    string QueueDir,
    string? HookJournalDir,
    bool RemoveAccount,
    bool RemoveData,
    bool KeepFlipGrants,
    bool Apply);
