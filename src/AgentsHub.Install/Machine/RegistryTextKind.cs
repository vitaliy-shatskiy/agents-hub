namespace AgentsHub.Install.Machine;

/// <summary>What a registry value holds, for a reader that writes the same kind back.</summary>
public enum RegistryTextKind
{
    Missing,

    /// <summary>REG_SZ.</summary>
    Plain,

    /// <summary>REG_EXPAND_SZ.</summary>
    Expandable,

    /// <summary>Any kind that is no text.</summary>
    Other,
}
