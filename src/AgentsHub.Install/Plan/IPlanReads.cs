using AgentsHub.Hooks;

namespace AgentsHub.Install.Plan;

/// <summary>Reads the plan needs that the machine port has no member for.</summary>
public interface IPlanReads
{
    /// <summary>As <see cref="SwapJournal.Read" /> judges it.</summary>
    SwapJournalState SwapJournal(string binDir);
}
