using System.Globalization;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Grants;

/// <summary>
///     Readings of an access list: entries are taken in order, as Windows does, so a deny before an allow wins.
/// </summary>
internal static class AccessReading
{
    /// <summary>List folder / read data, read extended attributes, read attributes, read control.</summary>
    public const int HubReadMask = 0x1 | 0x8 | 0x80 | 0x20000;

    /// <summary>Read and execute without Synchronize.</summary>
    public const int ReadExecuteMask = 0x200A9;

    /// <summary>Modify without Synchronize.</summary>
    public const int ModifyMask = 0x301BF;

    private const int GenericRead = unchecked((int)0x80000000);
    private const int GenericExecute = 0x20000000;
    private const int GenericAll = 0x10000000;

    /// <summary>Everyone, Authenticated Users, SERVICE, LOCAL, Local account, This Organization.</summary>
    private static readonly string[] WellKnown = ["S-1-1-0", "S-1-5-11", "S-1-5-6", "S-1-2-0", "S-1-5-113", "S-1-5-15"];

    /// <summary>The account's own SID comes first: the readings rely on it.</summary>
    public static IReadOnlyList<string> HubAccountSids(string accountSid, IReadOnlyList<string> groups)
    {
        return [accountSid, .. WellKnown, .. groups];
    }

    /// <summary>
    ///     A null list means no access list: anyone reads. <paramref name="ownInheritedNotCounted" />: an inherited allow entry
    ///     of the first SID gives nothing, since a memory root's grant must be its own.
    /// </summary>
    public static ReadState Read(IReadOnlyList<AccessEntry>? dacl, IReadOnlyList<string> sids, bool ownInheritedNotCounted = false)
    {
        if (dacl is null)
            return new ReadState(true, false, []);
        int allowed = 0, denied = 0;
        var isExplicit = false;
        List<string> deny = [];
        foreach (var ace in dacl)
        {
            var mask = Expand(ace.Mask);
            var mine = sids.Contains(ace.Sid, StringComparer.OrdinalIgnoreCase);
            var applies = mine && !ace.Inheritance.HasFlag(AceInheritance.InheritOnly);
            if (ace.Kind is AceKind.Deny or AceKind.DenyCallback)
            {
                deny.Add(DenyLine(ace, mine));
                if (applies)
                    denied |= mask & ~allowed;
                continue;
            }

            var first = string.Equals(ace.Sid, sids[0], StringComparison.OrdinalIgnoreCase);
            var inherited = ace.Inheritance.HasFlag(AceInheritance.Inherited);
            if (ace.Kind is not (AceKind.Allow or AceKind.AllowCallback) || !applies || (ownInheritedNotCounted && first && inherited))
                continue;
            allowed |= mask & ~denied;
            isExplicit |= first && !inherited && (mask & HubReadMask) == HubReadMask;
        }

        return new ReadState((allowed & HubReadMask) == HubReadMask, isExplicit, deny);
    }

    private static string DenyLine(AccessEntry ace, bool mine)
    {
        var childrenOnly = ace.Inheritance.HasFlag(AceInheritance.InheritOnly) ? " (children only)" : "";
        var applies = mine ? " - applies to the hub account" : "";
        return string.Create(CultureInfo.InvariantCulture, $"deny {ace.Sid} 0x{ace.Mask:X}{childrenOnly}{applies}");
    }

    /// <summary>
    ///     The entry a grant of <paramref name="spec" /> makes: own (not inherited, not inherit-only) with every right of
    ///     the spec; read-and-execute and Modify also inherited by files and subdirectories.
    /// </summary>
    public static bool HasOwn(IReadOnlyList<AccessEntry>? dacl, string sid, GrantSpec spec)
    {
        return spec.Right switch
        {
            GrantSpec.ReadRight => Read(dacl, [sid]).Explicit,
            GrantSpec.ReadExecuteRight => HasOwnInherited(dacl, sid, ReadExecuteMask),
            GrantSpec.ModifyRight => HasOwnInherited(dacl, sid, ModifyMask),
            _ => false,
        };
    }

    /// <summary>Not the inherited ones.</summary>
    public static IReadOnlyList<AccessEntry> OwnAllows(IReadOnlyList<AccessEntry>? dacl, string sid)
    {
        return
        [
            .. (dacl ?? []).Where(e => e.Kind is AceKind.Allow or AceKind.AllowCallback &&
                                       string.Equals(e.Sid, sid, StringComparison.OrdinalIgnoreCase) &&
                                       !e.Inheritance.HasFlag(AceInheritance.Inherited)),
        ];
    }

    private static bool HasOwnInherited(IReadOnlyList<AccessEntry>? dacl, string sid, int rights)
    {
        const AceInheritance both = AceInheritance.ObjectInherit | AceInheritance.ContainerInherit;
        return OwnAllows(dacl, sid).Any(e => !e.Inheritance.HasFlag(AceInheritance.InheritOnly) &&
                                             (e.Inheritance & both) == both && (Expand(e.Mask) & rights) == rights);
    }

    private static int Expand(int mask)
    {
        if ((mask & GenericRead) != 0)
            mask |= 0x120089;
        if ((mask & GenericExecute) != 0)
            mask |= 0x1200A0;
        if ((mask & GenericAll) != 0)
            mask |= 0x1F01FF;
        return mask;
    }
}
