namespace AgentsHub.Install.FirstInstall;

/// <summary>A journal left by an earlier first install.</summary>
public sealed record JournalFound(FirstInstallJournal Journal) : JournalRead;
