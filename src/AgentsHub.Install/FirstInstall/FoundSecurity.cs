using AgentsHub.Install.Machine;

namespace AgentsHub.Install.FirstInstall;

/// <summary>
///     The owner and access list of every entry of a found directory's tree, recorded before a close rewrites them and
///     written back by the undo. A record is <c>[owner, protected|inherits, own entries...]</c>; links are never followed.
/// </summary>
internal static class FoundSecurity
{
    private const string Protected = "protected";
    private const string Inherits = "inherits";
    private const string NoList = "no access list";

    /// <summary>Outermost first; none when <paramref name="root" /> does not exist.</summary>
    public static IReadOnlyList<JournalObject> Record(InstallMachine machine, FirstInstallJournal journal, string root)
    {
        List<JournalObject> records = [];
        Walk(machine, journal, root, records);
        return records;
    }

    /// <summary>Writes back only what differs now, and reads it back; a gone entry is nothing to undo.</summary>
    public static IReadOnlyList<string> Undo(InstallMachine machine, JournalObject item)
    {
        var acl = machine.AccessControl;
        var before = item.BeforeOrEmpty;
        if (before.Count < 2)
            throw new FormatException($"the security record of {item.Target} has no owner and protection");
        if (machine.Files.Stat(item.Target) is null || acl.Read(item.Target) is not { } now)
            return [];
        if (Same(now, before))
            return [];
        if (string.Equals(before[1], NoList, StringComparison.Ordinal))
            return [$"REMAINS: {item.Target} had no access list before this run: write it back by hand"];
        var entries = before.Skip(2).Select(EntryText.Parse).ToList();
        if (string.Equals(before[1], Protected, StringComparison.Ordinal))
        {
            acl.Protect(item.Target, entries);
        }
        else
        {
            acl.Reset(item.Target);
            foreach (var entry in entries)
                acl.Grant(item.Target, entry);
        }

        if (!string.Equals(acl.Read(item.Target)?.Owner, before[0], StringComparison.OrdinalIgnoreCase))
            acl.SetOwner(item.Target, before[0]);
        return acl.Read(item.Target) is { } back && Same(back, before)
            ? [$"undone: the owner and access list of {item.Target} written back as found"]
            : [$"REMAINS: the owner or access list of {item.Target} is not as it was before this run"];
    }

    private static void Walk(InstallMachine machine, FirstInstallJournal journal, string path, List<JournalObject> records)
    {
        if (journal.MadeItself(path) || machine.Files.Stat(path) is not { } facts)
            return;
        if (machine.AccessControl.Read(path) is { } security)
            records.Add(new JournalObject(ObjectKinds.Security, path, true, null, Format(security)));
        if (facts is { IsDirectory: true, IsReparsePoint: false })
            foreach (var child in machine.Files.List(path))
                Walk(machine, journal, child, records);
    }

    private static List<string> Format(SecurityFacts security)
    {
        if (security.Dacl is null)
            return [security.Owner, NoList];
        return [security.Owner, security.Protected ? Protected : Inherits, .. Own(security.Dacl).Select(EntryText.Format)];
    }

    private static bool Same(SecurityFacts now, IReadOnlyList<string> before)
    {
        if (!string.Equals(now.Owner, before[0], StringComparison.OrdinalIgnoreCase))
            return false;
        if (now.Dacl is null || string.Equals(before[1], NoList, StringComparison.Ordinal))
            return now.Dacl is null && string.Equals(before[1], NoList, StringComparison.Ordinal);
        return now.Protected == string.Equals(before[1], Protected, StringComparison.Ordinal) &&
               Own(now.Dacl).Select(EntryText.Format).SequenceEqual(before.Skip(2), StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<AccessEntry> Own(IReadOnlyList<AccessEntry> dacl)
    {
        return dacl.Where(e => !e.Inheritance.HasFlag(AceInheritance.Inherited));
    }
}
