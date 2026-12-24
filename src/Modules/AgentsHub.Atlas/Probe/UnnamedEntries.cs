namespace AgentsHub.Atlas.Probe;

/// <summary>Which access entries of a path stayed a SID, and so whose absence the probe can still tell.</summary>
public enum UnnamedEntries
{
    /// <summary>Every entry named: a missing entry of any account is a mismatch.</summary>
    None,

    /// <summary>Another domain's entries are unnamed: only a local account's missing entry is a mismatch.</summary>
    OtherDomain,

    /// <summary>The machine's own domain could not be read: no missing entry is observed.</summary>
    AnyAccount
}
