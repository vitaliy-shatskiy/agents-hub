namespace AgentsHub.Install.Machine;

/// <summary>
///     Owners and access lists. A link is read or written as itself, never its target. Grant and revoke keep the entry
///     order; the raw writes take SDDL, the form the flip records store.
/// </summary>
public interface IAccessControl
{
    /// <summary>Null when the entry does not exist.</summary>
    SecurityFacts? Read(string path);

    /// <summary>Merges into the SID's own entry of that inheritance, never replaces.</summary>
    void Grant(string path, AccessEntry entry);

    /// <summary>Like <c>icacls /grant:r</c>: replaces the SID's own allow entries; its deny entries stay.</summary>
    void GrantReplacing(string path, AccessEntry entry);

    /// <summary>An own entry that got more keeps the rest and Synchronize.</summary>
    void Revoke(string path, AccessEntry entry);

    /// <summary>Like <c>icacls /remove:g</c>: deny entries stay.</summary>
    void RemoveAll(string path, string sid);

    /// <summary>Protects the list from inheritance and sets exactly <paramref name="entries" />, in that order.</summary>
    void Protect(string path, IReadOnlyList<AccessEntry> entries);

    void SetOwner(string path, string sid);

    /// <summary>The entry and everything below it, links not followed.</summary>
    void SetOwnerTree(string path, string sid);

    /// <summary>Everything below the directory inherits again; links not followed.</summary>
    void ResetBelow(string path);

    /// <summary>The entry inherits again.</summary>
    void Reset(string path);

    /// <summary>The children's inherited entries follow the written list.</summary>
    void WritePropagated(string path, string sddl);

    /// <summary>Stored as given, with no propagation.</summary>
    void WriteEntry(string path, string sddl);
}
