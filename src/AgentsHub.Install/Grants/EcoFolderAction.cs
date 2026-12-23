namespace AgentsHub.Install.Grants;

public enum EcoFolderAction
{
    /// <summary>Missing: created, closed, then read for the hub account.</summary>
    Create,

    /// <summary>Someone else has an entry, an entry is inherited, or the owner lacks Modify: closed, then read.</summary>
    Close,

    /// <summary>Closed already; the hub account cannot read it yet.</summary>
    Grant,

    /// <summary>As it should be.</summary>
    Present,

    /// <summary>Refused: the reason says why; it blocks.</summary>
    Skip,
}
