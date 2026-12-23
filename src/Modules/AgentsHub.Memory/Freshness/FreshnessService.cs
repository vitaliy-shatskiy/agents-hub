using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Storage;

namespace AgentsHub.Memory.Freshness;

/// <summary>Marks facts stale from the <c>cites</c> edges whose source drifted since the fingerprint was recorded (D95).</summary>
/// <remarks>
/// A first sighting marks nothing. A changed or vanished source marks the fact; a linked <c>card</c> only when gone, since the link
/// does not depend on its words. Idempotent, and saved before the Indexer records the new fingerprints.
/// </remarks>
public sealed class FreshnessService(IMemoryService memory) : IFingerprintObserver
{
    public async Task<DriftOutcome> EdgesDriftedAsync(IReadOnlyList<CitingEdge> drifted, ChangeContext ctx,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(drifted);
        var errors = new List<string>();
        var reasons = new SortedDictionary<long, SortedSet<string>>();
        foreach (var e in drifted.Where(e => e.FingerprintSeen is not null && e.From.Ref.Kind == NodeKinds.Fact))
        {
            if (string.Equals(e.FingerprintSeen, e.To.Fingerprint, StringComparison.Ordinal))
                continue;
            if (e.To.Ref.Kind == NodeKinds.Card && e.To.Fingerprint is not null)
                continue; // a linked card that is there: its edit changes nothing the fact says
            if (!FactRef.TryParse(e.From.Ref.Key, out var fact))
            {
                errors.Add($"{e.From.Ref}: not a fact id, edge {e.EdgeId} skipped");
                continue;
            }

            if (!reasons.TryGetValue(fact.Id, out var set))
                reasons[fact.Id] = set = new SortedSet<string>(StringComparer.Ordinal);
            set.Add(e.To.Fingerprint is null ? $"{e.To.Ref.Key} gone" : $"{e.To.Ref.Key} changed");
        }

        // one writer call per distinct reason (usually one per changed source)
        foreach (var group in reasons.GroupBy(x => string.Join("; ", x.Value), StringComparer.Ordinal)
                     .OrderBy(g => g.Key, StringComparer.Ordinal))
            await memory.MarkStaleAsync([.. group.Select(x => x.Key)], group.Key, ctx, ct).ConfigureAwait(false);
        return new DriftOutcome(reasons.Count, errors);
    }
}