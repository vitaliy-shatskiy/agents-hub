namespace AgentsHub.Install.Upgrade;

/// <summary>The writes one moved-aside set accepted since the snapshot; First and Last are change numbers.</summary>
public sealed record AcceptedRows(long Count, long First, long Last);
