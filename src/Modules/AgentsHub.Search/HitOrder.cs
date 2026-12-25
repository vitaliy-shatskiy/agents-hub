namespace AgentsHub.Search;

/// <summary>The order find lists its hits in.</summary>
internal static class HitOrder
{
    /// <summary>
    /// Best score first. Recency only orders candidates the relevance rankings left level: those changed since
    /// <paramref name="since"/> the newest first, then the older ones by key.
    /// </summary>
    internal static List<(string Key, double Score)> ByScoreThenRecency(IEnumerable<(string Key, double Score)> fused,
        Func<string, DateTimeOffset> changedAt, DateTimeOffset since)
    {
        return
        [
            .. fused.OrderByDescending(f => f.Score)
                .ThenByDescending(f => changedAt(f.Key) is var at && at >= since ? at : DateTimeOffset.MinValue)
                .ThenBy(f => f.Key, StringComparer.Ordinal)
        ];
    }
}
