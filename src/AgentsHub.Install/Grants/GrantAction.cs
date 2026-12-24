namespace AgentsHub.Install.Grants;

public enum GrantAction
{
    /// <summary>The icacls line is made, logged first and read back after.</summary>
    Grant,

    /// <summary>The holder reads it already: nothing to do, nothing logged.</summary>
    Present,

    /// <summary>A link target inside a configured root, whose grant reaches it.</summary>
    Covered,

    /// <summary>No grant: the reason says why; it blocks when <see cref="PlannedGrant.Blocks" />.</summary>
    Skip,
}
