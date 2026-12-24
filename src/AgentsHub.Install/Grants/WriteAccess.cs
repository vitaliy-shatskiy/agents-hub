using System.Globalization;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Grants;

/// <summary>
///     Whether anyone outside a set of trusted writers can change an entry: its owner, no access list, another's allow
///     entry with a write right (callback kinds included, inherit-only not), or an entry of a kind not read here.
/// </summary>
public static class WriteAccess
{
    /// <summary>Every right that changes the entry, its content or its security.</summary>
    public const int WriteMask = 0x2 | 0x4 | 0x10 | 0x40 | 0x100 | 0x10000 | 0x40000 | 0x80000 | 0x40000000 | 0x10000000;

    /// <summary>Null when nobody outside <paramref name="writers" /> can change the entry; <paramref name="ignore" /> rights are not counted.</summary>
    public static string? Problem(IAccessControl acl, string path, IReadOnlyCollection<string> writers, int ignore = 0)
    {
        ArgumentNullException.ThrowIfNull(acl);
        ArgumentNullException.ThrowIfNull(writers);
        var security = acl.Read(path);
        if (security is null)
            return $"{path}: its access list cannot be read";
        if (!writers.Contains(security.Owner, StringComparer.OrdinalIgnoreCase))
            return $"{path} is owned by {security.Owner}";
        if (security.Dacl is null)
            return $"{path} has no access list: anyone may change it";
        var write = WriteMask & ~ignore;
        foreach (var ace in security.Dacl)
        {
            if (ace.Kind == AceKind.Other)
                return $"{path} has an access entry of a kind this check does not read";
            if (ace.Kind is not (AceKind.Allow or AceKind.AllowCallback) || ace.Inheritance.HasFlag(AceInheritance.InheritOnly) ||
                writers.Contains(ace.Sid, StringComparer.OrdinalIgnoreCase))
                continue;
            if ((ace.Mask & write) != 0)
                return string.Create(CultureInfo.InvariantCulture, $"{path} can be changed by {ace.Sid} (access 0x{ace.Mask:X})");
        }

        return null;
    }
}
