using System.Security.AccessControl;
using System.Security.Principal;
using AgentsHub.Install.Machine;
using System.Runtime.Versioning;

namespace AgentsHub.Install.Windows;

/// <summary>
///     Edits of an entry's own (not inherited) entries in their stored order: nothing is sorted, and an entry not named
///     stays where it was.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class DaclEdits
{
    private const AceFlags InheritanceFlags = AceFlags.ObjectInherit | AceFlags.ContainerInherit |
                                              AceFlags.NoPropagateInherit | AceFlags.InheritOnly;

    /// <summary>Empty when there is no list.</summary>
    public static List<GenericAce> Own(RawAcl? dacl)
    {
        return dacl is null ? [] : [.. dacl.Cast<GenericAce>().Where(a => (a.AceFlags & AceFlags.Inherited) == AceFlags.None)];
    }

    /// <summary>Merges into the SID's own entry of that kind and inheritance, or appends one; a deny put back by an undo stays a deny.</summary>
    public static void Grant(List<GenericAce> own, AccessEntry entry)
    {
        var index = own.FindIndex(a => IsOf(a, entry));
        if (index >= 0)
            own[index] = WithMask((CommonAce)own[index], ((CommonAce)own[index]).AccessMask | entry.Mask);
        else
            own.Add(OwnAce(entry));
    }

    /// <summary>Like icacls <c>/grant:r</c>: the SID's own allow entries are replaced where the first stood; deny entries stay.</summary>
    public static void GrantReplacing(List<GenericAce> own, AccessEntry entry)
    {
        var sid = new SecurityIdentifier(entry.Sid);
        var first = own.FindIndex(a => IsAllowOfSid(a, sid));
        _ = own.RemoveAll(a => IsAllowOfSid(a, sid));
        own.Insert(first < 0 ? own.Count : first, OwnAce(entry));
    }

    /// <summary>What stays of each matching entry is <see cref="AccessMask.Left" />.</summary>
    public static void Revoke(List<GenericAce> own, AccessEntry entry)
    {
        for (var i = own.Count - 1; i >= 0; i--)
        {
            if (!IsOf(own[i], entry))
                continue;
            var ace = (CommonAce)own[i];
            var left = AccessMask.Left(ace.AccessMask, entry.Mask);
            if (left == 0)
                own.RemoveAt(i);
            else
                own[i] = WithMask(ace, left);
        }
    }

    /// <summary>Like icacls <c>/remove:g</c>: deny entries stay.</summary>
    public static void RemoveAll(List<GenericAce> own, string sid)
    {
        var identifier = new SecurityIdentifier(sid);
        _ = own.RemoveAll(a => IsAllowOfSid(a, identifier));
    }

    public static RawAcl ToAcl(IEnumerable<GenericAce> entries)
    {
        var acl = new RawAcl(GenericAcl.AclRevision, 0);
        foreach (var ace in entries)
            acl.InsertAce(acl.Count, ace);
        return acl;
    }

    public static GenericAce Ace(AccessEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return new CommonAce((AceFlags)(int)entry.Inheritance, Qualifier(entry), entry.Mask,
            new SecurityIdentifier(entry.Sid), false, null);
    }

    public static AccessEntry Entry(GenericAce ace)
    {
        ArgumentNullException.ThrowIfNull(ace);
        var inheritance = (AceInheritance)(int)(ace.AceFlags & (InheritanceFlags | AceFlags.Inherited));
        if (ace is not QualifiedAce q)
            return new AccessEntry("", AceKind.Other, 0, inheritance);
        var kind = (q.AceQualifier, q.IsCallback) switch
        {
            (AceQualifier.AccessAllowed, false) => AceKind.Allow,
            (AceQualifier.AccessAllowed, true) => AceKind.AllowCallback,
            (AceQualifier.AccessDenied, false) => AceKind.Deny,
            (AceQualifier.AccessDenied, true) => AceKind.DenyCallback,
            _ => AceKind.Other,
        };
        return new AccessEntry(q.SecurityIdentifier.Value, kind, q.AccessMask, inheritance);
    }

    private static AceQualifier Qualifier(AccessEntry entry)
    {
        return entry.Kind switch
        {
            AceKind.Allow => AceQualifier.AccessAllowed,
            AceKind.Deny => AceQualifier.AccessDenied,
            _ => throw new ArgumentException($"an entry of kind {entry.Kind} is never written", nameof(entry)),
        };
    }

    private static GenericAce OwnAce(AccessEntry entry)
    {
        return Ace(entry with { Inheritance = entry.Inheritance & ~AceInheritance.Inherited });
    }

    private static CommonAce WithMask(CommonAce ace, int mask)
    {
        return new CommonAce(ace.AceFlags, ace.AceQualifier, mask, ace.SecurityIdentifier, false, null);
    }

    private static bool IsAllowOfSid(GenericAce ace, SecurityIdentifier sid)
    {
        return ace is QualifiedAce { AceQualifier: AceQualifier.AccessAllowed } q && q.SecurityIdentifier == sid;
    }

    private static bool IsOf(GenericAce ace, AccessEntry entry)
    {
        return ace is CommonAce { IsCallback: false } c && c.AceQualifier == Qualifier(entry) &&
               string.Equals(c.SecurityIdentifier.Value, entry.Sid, StringComparison.OrdinalIgnoreCase) &&
               (c.AceFlags & InheritanceFlags) == ((AceFlags)(int)entry.Inheritance & InheritanceFlags);
    }
}
