namespace AgentsHub.Install.FirstInstall;

/// <summary>Someone besides SYSTEM and Administrators owns or may write it: never parsed, the run is blocked.</summary>
public sealed record JournalUntrusted(string Reason) : JournalRead;
