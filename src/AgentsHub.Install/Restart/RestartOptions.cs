namespace AgentsHub.Install.Restart;

/// <summary>What <c>aghub install restart</c> does besides the restart itself.</summary>
/// <param name="WipeData">Start on an empty database: exactly the database file set is deleted while the service is stopped.</param>
/// <param name="ConfirmWipe">The confirm flag the wipe requires; refused without the wipe.</param>
/// <param name="NoBackup">Wipe without a verified copy first; refused without the wipe.</param>
/// <param name="Aghub">The CLI that asks the hub for the copy (full path under <c>&lt;DataDir&gt;\bin</c>); null: the one beside the service.</param>
public sealed record RestartOptions(bool WipeData, bool ConfirmWipe, bool NoBackup, string? Aghub);
