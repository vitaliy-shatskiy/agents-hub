namespace AgentsHub.Search;

/// <summary>
/// Reciprocal rank fusion (D34), best first, ties by key in ordinal order (so <c>fact:F-10</c> sorts before <c>fact:F-2</c>).
/// A key counts once per ranking, at its best place.
/// </summary>
public sealed class RankFusion : IRankFusion
{
    public IReadOnlyList<(string Key, double Score)> Fuse(IReadOnlyList<IReadOnlyList<string>> rankings, int k = 60)
    {
        ArgumentNullException.ThrowIfNull(rankings);
        ArgumentOutOfRangeException.ThrowIfNegative(k);
        var scores = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var ranking in rankings)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var rank = 0;
            foreach (var key in ranking)
            {
                rank++;
                if (seen.Add(key))
                    scores[key] = scores.GetValueOrDefault(key) + 1.0 / (k + rank);
            }
        }

        return
        [
            .. scores.OrderByDescending(s => s.Value).ThenBy(s => s.Key, StringComparer.Ordinal)
                .Select(s => (s.Key, s.Value))
        ];
    }
}