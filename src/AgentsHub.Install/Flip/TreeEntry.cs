namespace AgentsHub.Install.Flip;

/// <summary>With an error, owner and access are both null.</summary>
internal sealed record TreeEntry(string Path, string? Owner, string? Access, string? Error);
