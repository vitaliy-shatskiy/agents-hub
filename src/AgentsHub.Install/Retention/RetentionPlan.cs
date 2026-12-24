namespace AgentsHub.Install.Retention;

/// <summary>
///     Which version directories under bin to keep and which to remove; the installed version's and the current one's are
///     neither counted nor listed. <see cref="Keep" /> holds version keys, <see cref="Remove" /> full paths.
/// </summary>
public sealed record RetentionPlan(IReadOnlyList<string> Keep, IReadOnlyList<string> Remove)
{
    /// <summary>
    ///     The versions of the paths in <paramref name="keep" /> come first (an upgrade's rollback), then the newest others by
    ///     directory creation time, up to <paramref name="retain" />; stamped siblings count once, leftovers always go.
    /// </summary>
    public static RetentionPlan For(IReadOnlyList<VersionDirectory> dirs, string version, IReadOnlyList<string> keep,
        string? target, int retain)
    {
        ArgumentNullException.ThrowIfNull(dirs);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(keep);
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { version };
        if (target is not null)
            skip.UnionWith(dirs.Where(d => SamePath(d.Dir, target)).Select(d => d.Key));
        var others = dirs.Where(d => !skip.Contains(d.Key)).ToList();
        var retained = others.Where(d => !d.Leftover && keep.Any(k => SamePath(k, d.Dir))).Select(d => d.Key)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var newest = others.Where(d => !d.Leftover)
            .GroupBy(d => d.Key, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Max(d => d.CreatedUtc))
            .Select(g => g.Key)
            .Where(k => !retained.Contains(k, StringComparer.OrdinalIgnoreCase))
            .ToList();
        retained.AddRange(newest.Take(Math.Max(0, retain - retained.Count)));
        return new RetentionPlan(retained,
            [
                .. others.Where(d => d.Leftover || !retained.Contains(d.Key, StringComparer.OrdinalIgnoreCase))
                    .Select(d => d.Dir),
            ]);
    }

    internal static bool SamePath(string a, string b)
    {
        return string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }
}
