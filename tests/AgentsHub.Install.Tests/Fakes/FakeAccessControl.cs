using System.Globalization;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Tests.Fakes;

/// <summary>
///     Security descriptors by path in memory: nothing propagates to children, and the fake does not render SDDL.
/// </summary>
internal sealed class FakeAccessControl(CallLog log) : IAccessControl
{
    private readonly Dictionary<string, SecurityFacts> _entries = new(StringComparer.OrdinalIgnoreCase);

    public SecurityFacts? Read(string path)
    {
        log.Read($"acl read {path}");
        return _entries.GetValueOrDefault(path);
    }

    public void Grant(string path, AccessEntry entry)
    {
        log.Write($"acl grant {path} {Describe(entry)}");
        var dacl = Dacl(path);
        var own = dacl.FindIndex(e => IsOwn(e, entry.Sid) && e.Kind == entry.Kind && e.Inheritance == entry.Inheritance);
        if (own < 0)
            dacl.Add(entry);
        else
            dacl[own] = dacl[own] with { Mask = dacl[own].Mask | entry.Mask };
        Store(path, dacl);
    }

    public void GrantReplacing(string path, AccessEntry entry)
    {
        log.Write($"acl grant-replacing {path} {Describe(entry)}");
        var dacl = Dacl(path);
        // icacls /grant:r replaces the granted rights only: deny entries stay
        dacl.RemoveAll(e => IsOwn(e, entry.Sid) && e.Kind is AceKind.Allow or AceKind.AllowCallback);
        dacl.Add(entry);
        Store(path, dacl);
    }

    public void Revoke(string path, AccessEntry entry)
    {
        log.Write($"acl revoke {path} {Describe(entry)}");
        var dacl = Dacl(path)
            .Select(e => IsOwn(e, entry.Sid) && e.Kind == entry.Kind && e.Inheritance == entry.Inheritance
                ? e with { Mask = AccessMask.Left(e.Mask, entry.Mask) }
                : e)
            .Where(e => e.Mask != 0)
            .ToList();
        Store(path, dacl);
    }

    public void RemoveAll(string path, string sid)
    {
        log.Write($"acl remove-all {path} {sid}");
        var dacl = Dacl(path);
        dacl.RemoveAll(e => IsOwn(e, sid) && e.Kind is AceKind.Allow or AceKind.AllowCallback);
        Store(path, dacl);
    }

    public void Protect(string path, IReadOnlyList<AccessEntry> entries)
    {
        log.Write($"acl protect {path} {string.Join("; ", entries.Select(Describe))}");
        _entries[path] = Get(path) with { Protected = true, Dacl = [.. entries] };
    }

    public void SetOwner(string path, string sid)
    {
        log.Write($"acl set-owner {path} {sid}");
        _entries[path] = Get(path) with { Owner = sid };
    }

    public void SetOwnerTree(string path, string sid)
    {
        log.Write($"acl set-owner-tree {path} {sid}");
        Get(path);
        foreach (var key in TreeOf(path))
            _entries[key] = _entries[key] with { Owner = sid };
    }

    public void ResetBelow(string path)
    {
        log.Write($"acl reset-below {path}");
        Get(path);
        foreach (var key in TreeOf(path).Where(k => !string.Equals(k, path, StringComparison.OrdinalIgnoreCase)))
            _entries[key] = Inheriting(_entries[key]);
    }

    public void Reset(string path)
    {
        log.Write($"acl reset {path}");
        _entries[path] = Inheriting(Get(path));
    }

    public void WritePropagated(string path, string sddl)
    {
        log.Write($"acl write-propagated {path} {sddl}");
        _entries[path] = Get(path) with { Sddl = sddl };
    }

    public void WriteEntry(string path, string sddl)
    {
        log.Write($"acl write-entry {path} {sddl}");
        _entries[path] = Get(path) with { Sddl = sddl };
    }

    /// <summary>Arranges without a recorded call.</summary>
    public void Set(string path, SecurityFacts facts)
    {
        _entries[path] = facts;
    }

    public static string Describe(AccessEntry entry)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{entry.Sid} {entry.Kind} 0x{entry.Mask:X} {entry.Inheritance}");
    }

    private static bool IsOwn(AccessEntry entry, string sid)
    {
        return !entry.Inheritance.HasFlag(AceInheritance.Inherited) && string.Equals(entry.Sid, sid, StringComparison.OrdinalIgnoreCase);
    }

    private static SecurityFacts Inheriting(SecurityFacts facts)
    {
        return facts with { Protected = false, Dacl = [.. (facts.Dacl ?? []).Where(e => e.Inheritance.HasFlag(AceInheritance.Inherited))] };
    }

    private List<string> TreeOf(string path)
    {
        var below = path.TrimEnd('\\') + "\\";
        return
        [
            .. _entries.Keys.Where(k => string.Equals(k, path, StringComparison.OrdinalIgnoreCase) ||
                                        k.StartsWith(below, StringComparison.OrdinalIgnoreCase)),
        ];
    }

    private List<AccessEntry> Dacl(string path)
    {
        return [.. Get(path).Dacl ?? []];
    }

    private void Store(string path, List<AccessEntry> dacl)
    {
        _entries[path] = _entries[path] with { Dacl = dacl };
    }

    private SecurityFacts Get(string path)
    {
        return _entries.TryGetValue(path, out var facts) ? facts : throw new FileNotFoundException("no such entry", path);
    }
}
