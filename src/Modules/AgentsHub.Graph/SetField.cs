namespace AgentsHub.Graph;

/// <summary>One top-level attribute field a count reads from nodes of NodeKind.</summary>
public sealed record SetField(string NodeKind, string Field, SetFieldOp Op);
