namespace AgentsHub.Graph;

/// <summary>
/// The node cut of an oversized set: a fair share per kind, lowest ids first. A cut by id alone would let the oldest
/// kind fill the set and hide later ones.
/// </summary>
internal static class SetCut
{
    public static List<T> FairByKind<T>(IReadOnlyList<T> nodes, Func<T, string> kindOf, int limit)
    {
        if (nodes.Count <= limit)
            return [.. nodes];
        var kinds = nodes.GroupBy(kindOf, StringComparer.Ordinal).Select(g => g.ToList()).OrderBy(g => g.Count)
            .ThenBy(g => kindOf(g[0]), StringComparer.Ordinal).ToList();
        var kept = new HashSet<T>();
        var left = limit;
        // water filling, smallest kinds first, so the cut keeps exactly the limit
        for (var i = 0; i < kinds.Count; i++)
        {
            var take = Math.Min(left / (kinds.Count - i), kinds[i].Count);
            kept.UnionWith(kinds[i].Take(take));
            left -= take;
        }

        return [.. nodes.Where(kept.Contains)];
    }
}
