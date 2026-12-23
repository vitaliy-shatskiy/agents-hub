using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Flip;

/// <summary>
///     Undoes one flip grant from its record, then sweeps the whole tree. The directory's recorded list is written only
///     while its list is the one after the grant (or already the one before: a cut revoke goes on). Left with a REMAINS
///     line: an entry whose protection or own entries changed while flipped (never put back over the owner's change), a
///     recorded path outside the directory or behind a link now (a junction would carry the write elsewhere).
/// </summary>
public static class FlipRestore
{
    private const string RestoreHint =
        "to let the revoke finish, write back its list from before the grant with aghub install restore-access and this entry " +
        "(a dry run; --apply writes it), or keep the owner's change with aghub install flip-accept and this entry; then flip-revoke again";

    /// <summary>A REMAINS line keeps the row.</summary>
    public static GrantRemover.FlipRevoke Revoker(GrantGuard guard)
    {
        ArgumentNullException.ThrowIfNull(guard);
        return row => Revoke(guard, row);
    }

    /// <summary>The residue under the directory follows as REMAINS lines, whatever the undo did.</summary>
    public static IReadOnlyList<string> Revoke(GrantGuard guard, GrantRow row)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(row);
        var before = FlipRecord.Before(row);
        List<string> lines = [];
        try
        {
            lines.AddRange(Restore(guard, row, before));
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            lines.Add($"REMAINS: grant on {row.Path} ({e.Message.Trim()})");
        }

        HashSet<string> recorded = new((before ?? []).Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
        lines.AddRange(FlipResidue.Lines(guard.Machine, row.Path, row.Sid, recorded).Select(l => $"REMAINS: {l}"));
        return lines;
    }

    /// <summary>
    ///     Why a recorded entry is not written now, else null: a record is trusted only inside its grant's directory, and a
    ///     junction on a parent would redirect the write.
    /// </summary>
    public static string? OutsideOrRedirected(GrantGuard guard, string dir, string path)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(path);
        if (!Path.IsPathFullyQualified(path) || GrantPaths.NotLocalDrive(path) || !GrantPaths.IsOrContains(dir, path))
            return $"it lies outside the flip directory {PathData.Format(dir)}, and a record is trusted only inside it";
        var current = GrantPaths.Full(dir);
        var parts = GrantPaths.Full(path)[current.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts.SkipLast(1))
        {
            current = Path.Join(current, part);
            if (guard.IsLink(current))
                return $"{PathData.Format(current)} on the way to it is a link now, which would carry the write elsewhere";
        }

        return null;
    }

    private static List<string> Restore(GrantGuard guard, GrantRow row, IReadOnlyList<RecordedEntry>? before)
    {
        var dir = row.Path;
        if (before is null || !GrantPaths.Same(before[0].Path, dir))
            return [$"REMAINS: grant on {dir} (no record of the access lists before the grant: put them back by hand)"];
        if (guard.Resolve(dir).Link is { } link)
            return [$"REMAINS: grant on {dir} (it is a link or lies behind the link {link} now: the recorded lists would land on another path; nothing was restored)"];
        var now = FlipTree.Read(guard.Machine, dir);
        if (now.Access is null)
            return [$"REMAINS: grant on {dir} ({now.Error}; nothing was restored)"];
        if (!string.Equals(now.Access, before[0].Access, StringComparison.Ordinal))
        {
            var after = FlipRecord.After(row);
            if (after is null)
                return [$"REMAINS: grant on {dir} (the record of the grant is not complete (a run cut short): run flip-grant again to complete it, then flip-revoke)"];
            if (!string.Equals(now.Access, after, StringComparison.Ordinal))
                return [$"REMAINS: grant on {dir} (its access list changed since the grant (now {now.Access}, then {after}); nothing was restored)"];
            guard.Machine.AccessControl.WritePropagated(dir, before[0].Access);
        }

        List<string> lines = [.. before.Select((e, i) => Written(guard, dir, e, i == 0)).OfType<string>()];
        GiveOwnersBack(guard, row, before);
        if (FlipSddl.Parse(FlipTree.Read(guard.Machine, dir).Access) is { } back && FlipSddl.HasModify(back, row.Sid))
            lines.Add($"REMAINS: grant on {dir} (the entry is still there)");
        return lines;
    }

    /// <summary>A REMAINS line when the entry is left.</summary>
    private static string? Written(GrantGuard guard, string dir, RecordedEntry entry, bool isDirectory)
    {
        if (!isDirectory && OutsideOrRedirected(guard, dir, entry.Path) is { } why)
            return $"REMAINS: {PathData.Format(entry.Path)} is left as it is: {why}";
        if (guard.Machine.Files.Stat(entry.Path) is null)
            return null;
        // an entry that cannot be read is left to the sweep, which names it
        if (FlipTree.Read(guard.Machine, entry.Path).Access is not { } current || string.Equals(current, entry.Access, StringComparison.Ordinal))
            return null;
        // the directory's own list was checked before; the write that propagated may have reordered its entries
        if (!isDirectory && !string.Equals(OwnPart(current), OwnPart(entry.Access), StringComparison.Ordinal))
            return $"REMAINS: {PathData.Format(entry.Path)} is left as it is now: its protection or its own entries changed while flipped; {RestoreHint}";
        guard.Machine.AccessControl.WriteEntry(entry.Path, entry.Access);
        return null;
    }

    /// <summary>Whatever the hub account owns gets its recorded owner back; an unrecorded entry gets the directory's.</summary>
    private static void GiveOwnersBack(GrantGuard guard, GrantRow row, IReadOnlyList<RecordedEntry> before)
    {
        Dictionary<string, string> owners = new(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in before)
            owners[entry.Path] = entry.Owner;
        // an entry that cannot be read is left to the sweep, which names it
        foreach (var entry in FlipTree.Walk(guard.Machine, row.Path).Where(e => e.Error is null).ToList())
        {
            if (!string.Equals(entry.Owner, row.Sid, StringComparison.OrdinalIgnoreCase))
                continue;
            var owner = owners.GetValueOrDefault(entry.Path) ?? before[0].Owner;
            if (owner.Length > 0 && !string.Equals(owner, row.Sid, StringComparison.OrdinalIgnoreCase))
                guard.Machine.AccessControl.SetOwner(entry.Path, owner);
        }
    }

    private static string OwnPart(string access)
    {
        return FlipSddl.Parse(access) is { } acl ? FlipSddl.OwnPart(acl) : "unreadable: " + access;
    }
}
