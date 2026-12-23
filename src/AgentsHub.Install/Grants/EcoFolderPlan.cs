namespace AgentsHub.Install.Grants;

/// <summary>Path is the folder, null when the flag path is refused.</summary>
public sealed record EcoFolderPlan(string? Path, string Flag, EcoFolderAction Action, string? Reason)
{
    public bool Blocks => Action == EcoFolderAction.Skip;
}
