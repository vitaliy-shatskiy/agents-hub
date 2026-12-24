namespace AgentsHub.Install.FirstInstall;

/// <summary>The run is blocked: nothing is undone or changed.</summary>
public sealed record JournalUnreadable(string Reason) : JournalRead;
