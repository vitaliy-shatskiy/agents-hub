using AgentsHub.Hooks;
using AgentsHub.Install.Plan;

namespace AgentsHub.Install.Tests.Fakes.Plan;

/// <summary>The journal state as arranged; the real file system is never read.</summary>
internal sealed class FakePlanReads : IPlanReads
{
    public SwapJournalState Journal { get; set; } = SwapJournalState.None;

    public SwapJournalState SwapJournal(string binDir)
    {
        return Journal;
    }
}
