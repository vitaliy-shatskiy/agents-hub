using AgentsHub.Graph;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory.Persistence;
using AgentsHub.Storage;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Freshness;

/// <summary>Fingerprints of <c>card</c> nodes (D95): the card's content hash; null when unknown or gone.</summary>
/// <remarks>Implemented here so Graph never reads <c>mem_*</c>. Paths are normalised on both sides.</remarks>
public sealed class CardFingerprinter(HubReader reader) : IFingerprinter
{
    public IReadOnlyList<string> Kinds { get; } = [NodeKinds.Card];

    public Task<string?> FingerprintAsync(NodeRef source, CancellationToken ct)
    {
        var key = NodeKey(source.Key);
        var native = key.Replace('/', '\\');
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return reader.ReadAsync<MemoryDbContext, string?>(async (db, c) =>
        {
            // RealPath is NOCASE: a superset of the platform's match, narrowed here
            var rows = await db.Cards.Where(x => x.RealPath == key || x.RealPath == native || x.RealPath == source.Key)
                .OrderBy(x => x.Id).Select(x => new { x.RealPath, x.ContentHash }).ToListAsync(c).ConfigureAwait(false);
            // a gone card has no fingerprint, like a card that never was
            return rows.FirstOrDefault(x => string.Equals(NodeKey(x.RealPath), key, comparison))?.ContentHash is
            { Length: > 0 } hash
                ? hash
                : null;
        }, ct);
    }

    public static string NodeKey(string realPath)
    {
        return TextRefScan.NormalizePath(realPath) ?? realPath;
    }
}