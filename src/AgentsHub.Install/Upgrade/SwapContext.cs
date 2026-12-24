using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;

namespace AgentsHub.Install.Upgrade;

/// <summary>What every swap order works on.</summary>
/// <param name="Database">The live database file, whose set includes -wal and -shm.</param>
/// <param name="PipeName">The agents' pipe.</param>
/// <param name="Reads">The swap journal's state.</param>
public sealed record SwapContext(
    InstallMachine Machine,
    string BinDir,
    string DataDir,
    string Database,
    string PipeName,
    string AccountSid,
    IUpgradeDatabase Data,
    IPlanReads Reads,
    ISwapChecks Checks,
    CommandNames Commands)
{
    public string Journal => SwapJournalFile.JournalPath(BinDir);

    /// <summary>The command that repairs or continues.</summary>
    public string ApplyCommand => $"{Commands.Install} {Commands.Apply}";
}
