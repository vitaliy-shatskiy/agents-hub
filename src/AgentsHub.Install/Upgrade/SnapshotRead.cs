namespace AgentsHub.Install.Upgrade;

/// <summary>QuickCheck is <c>ok</c> or its first problem; MaxSeq the highest change number.</summary>
public sealed record SnapshotRead(string QuickCheck, long MaxSeq);
