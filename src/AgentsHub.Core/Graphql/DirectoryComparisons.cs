using System.Collections.Concurrent;
using AgentsHub.Memory;
using AgentsHub.Storage;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The comparisons of the switch screen, each kept until the next change-log row (D151: cached until the next
///     memory change).
/// </summary>
public sealed class DirectoryComparisons
{
    private readonly ConcurrentDictionary<string, (long Seq, DirectoryRoundTrip Trip)> _cache =
        new(StringComparer.Ordinal);

    /// <summary>The round trip of <paramref name="path" /> (key <paramref name="key" />), computed again only after a change.</summary>
    public async Task<DirectoryRoundTrip> TripAsync(string key, string path, IMemoryDirectories directories,
        HubReader reader, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(directories);
        ArgumentNullException.ThrowIfNull(reader);
        var seq = await reader.ReadAsync((connection, c) => ChangeLogReader.NewestSeqAsync(connection, c), ct)
            .ConfigureAwait(false);
        if (_cache.TryGetValue(key, out var held) && held.Seq == seq)
            return held.Trip;
        var trip = await directories.RoundTripAsync(path, ct).ConfigureAwait(false);
        _cache[key] = (seq, trip);
        return trip;
    }
}
