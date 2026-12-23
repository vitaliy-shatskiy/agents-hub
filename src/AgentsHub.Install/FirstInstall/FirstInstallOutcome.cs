namespace AgentsHub.Install.FirstInstall;

/// <summary>What a first install (or the undo of a cut one) printed, and its exit: 0 installed, 1 failed and undone or REMAINS, 2 blocked with nothing changed.</summary>
public sealed record FirstInstallOutcome(IReadOnlyList<string> Lines, int Exit);
