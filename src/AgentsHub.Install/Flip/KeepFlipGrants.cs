using AgentsHub.Install.Grants;

namespace AgentsHub.Install.Flip;

/// <summary>
///     <c>--keep-flip-grants</c>: every flip grant stays, and every grant on a flip directory or above it, because the
///     revoke puts the directory's list back only while it still holds those. True = remove the row.
/// </summary>
public static class KeepFlipGrants
{
    public static Func<GrantRow, bool> Filter(InstallLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        var flips = log.Rows.Where(FlipRecord.IsFlip).Select(r => r.Path).ToList();
        var kept = log.Rows.Where(r => FlipRecord.IsFlip(r) || flips.Exists(f => GrantPaths.IsOrContains(r.Path, f))).Select(Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return row => !kept.Contains(Key(row));
    }

    private static string Key(GrantRow row)
    {
        return $"{row.Right}|{row.Sid}|{row.Path}";
    }
}
