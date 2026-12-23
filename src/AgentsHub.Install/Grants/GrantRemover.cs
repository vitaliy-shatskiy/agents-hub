namespace AgentsHub.Install.Grants;

/// <summary>
///     Removes exactly the logged grants a filter selects - nothing on a path the log does not name - newest first, each
///     read back. A gone path drops a read row; a flip row or an unreadable row on a gone path stays with a REMAINS line (a
///     moved tree keeps the Modify entry), as does a row that cannot be removed. A read grant is revoked
///     here (its rights plus Synchronize, its spec's inheritance; an entry that got more keeps the rest and Synchronize); a Modify row goes
///     to the flip revoke given or stays; a row whose spec the table does not know stays (never revoked by guess).
/// </summary>
public static class GrantRemover
{
    /// <summary>A flip row's revoke: its lines, a REMAINS line keeping the row.</summary>
    public delegate IReadOnlyList<string> FlipRevoke(GrantRow row);

    public static GrantRun Remove(GrantGuard guard, InstallLog log, Func<GrantRow, bool> select, bool apply, FlipRevoke? flipRevoke = null)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(select);
        var chosen = log.Rows.Where(select).Reverse().ToList();
        List<string> lines = [];
        try
        {
            foreach (var row in chosen)
                lines.AddRange(RemoveOne(guard, log, row, apply, flipRevoke));
        }
        finally
        {
            // the rows removed so far leave the log even when a later one throws (cancellation, a failed read)
            if (apply && chosen.Count > 0)
                log.Save();
        }

        return new GrantRun(lines, lines.Exists(VerbRun.IsRemains) ? "a grant remains" : null);
    }

    private static IReadOnlyList<string> RemoveOne(GrantGuard guard, InstallLog log, GrantRow row, bool apply, FlipRevoke? flipRevoke)
    {
        if (guard.Machine.Files.Stat(row.Path) is null)
            return Gone(log, row, apply);

        if (!apply)
            return [$"would remove {row.Whose} {row.Right} grant ({row.SpecText}) from {row.Path}"];

        var said = Revoke(guard, row, flipRevoke);
        if (!said.Any(VerbRun.IsRemains))
        {
            log.Remove(row);
            return [.. said, $"removed {row.Whose} {row.Right} grant from {row.Path}"];
        }

        return [.. said, $"its record stays: the grant on {row.Path} is removed by the next uninstall or flip-revoke once the entries named are fixed"];
    }

    /// <summary>
    ///     Only a read row on a gone path drops: a moved directory keeps a flip's Modify entry, so a flip row stays as the trace of
    ///     where the account can still write, and a row the table cannot read is never dropped by guess.
    /// </summary>
    private static IReadOnlyList<string> Gone(InstallLog log, GrantRow row, bool apply)
    {
        if (KnownSpec(row) is not { } spec)
            return [Unknown(row)];
        if (!spec.IsRead)
            return [$"REMAINS: grant on {row.Path} (a flip grant whose directory is gone: a tree moved elsewhere keeps the account's Modify entry; find it and remove that entry by hand, then the record)"];
        if (apply)
            log.Remove(row);
        return [$"grant on {row.Path}: the path is gone, nothing to remove"];
    }

    /// <summary>The row's spec when its spec, right and kind are all ones this installer grants; else null.</summary>
    private static GrantSpec? KnownSpec(GrantRow row)
    {
        return row.Spec is { } spec && string.Equals(spec.Right, row.Right, StringComparison.Ordinal) && PlannedGrant.IsKnownKind(row.Kind)
            ? spec
            : null;
    }

    private static string Unknown(GrantRow row)
    {
        return $"REMAINS: grant on {row.Path} (its kind '{row.Kind}', spec '{row.SpecText}' and right '{row.Right}' are not a grant this installer revokes)";
    }

    private static IReadOnlyList<string> Revoke(GrantGuard guard, GrantRow row, FlipRevoke? flipRevoke)
    {
        if (KnownSpec(row) is not { } spec)
            return [Unknown(row)];
        if (!spec.IsRead && flipRevoke is null)
            return [$"REMAINS: grant on {row.Path} (a flip grant: revoked by flip-revoke, which puts back its recorded access lists)"];
        var acl = guard.Machine.AccessControl;
        try
        {
            if (!spec.IsRead)
                return flipRevoke!(row); // not null: the return above
            acl.Revoke(row.Path, spec.EntryFor(row.Sid));
            return AccessReading.HasOwn(acl.Read(row.Path)?.Dacl, row.Sid, spec)
                ? [$"REMAINS: grant on {row.Path} (the entry is still there)"]
                : [];
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // any failure of one row (the adapter throws Win32Exception) keeps that row and goes on
            return [$"REMAINS: grant on {row.Path} ({e.Message.Trim()})"];
        }
    }
}
