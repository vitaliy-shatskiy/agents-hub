namespace AgentsHub.Install.Machine;

/// <summary>A cloud-files placeholder is a reparse point but no link.</summary>
public enum LinkKind
{
    Junction,
    SymbolicLink,
    CloudFiles,
    Other,
}
