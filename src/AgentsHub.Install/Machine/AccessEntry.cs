namespace AgentsHub.Install.Machine;

/// <summary>The mask includes Synchronize where granted.</summary>
public sealed record AccessEntry(string Sid, AceKind Kind, int Mask, AceInheritance Inheritance);
