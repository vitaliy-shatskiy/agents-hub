using AgentsHub.Install.Plan;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary>The plan's swap journal reader, shared with the session-start hook.</summary>
public sealed class SwapJournalReads : IPlanReads
{
    public SwapJournalState SwapJournal(string binDir)
    {
        return Hooks.SwapJournal.Read(binDir);
    }
}
