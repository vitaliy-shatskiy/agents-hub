namespace AgentsHub.Install.Settings;

/// <summary>Full paths; an empty string for an optional value not configured.</summary>
public sealed record HubLineValues(
    string DataDir,
    string QueueDir,
    string HookJournalDir,
    string BackupDir,
    string OwnerSid,
    string EcoFlagPath,
    string AgentUsageSnapshot,
    string AgentUsageTask,
    string GitPath);
