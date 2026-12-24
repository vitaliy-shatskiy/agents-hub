namespace AgentsHub.Install.Upgrade;

/// <summary>Exit 0 done, 1 failed, rolled back or repaired only; State says what serves now.</summary>
public sealed record UpgradeResult(int Exit, string State, IReadOnlyList<string> Lines);
