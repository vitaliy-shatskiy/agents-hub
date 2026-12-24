namespace AgentsHub.Install.Flip;

/// <summary>Owner is a SID, Access an SDDL access list.</summary>
public sealed record RecordedEntry(string Path, string Owner, string Access);
