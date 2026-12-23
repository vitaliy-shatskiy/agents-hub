using AgentsHub.Atlas;
using AgentsHub.Graph.Indexing;
using AgentsHub.Storage;

namespace AgentsHub.Core;

/// <summary>
///     The hub's <see cref="IIndexer" />: the real Indexer is built on the first run, after
///     <see cref="AtlasSourcesProvider" /> answered, because it takes the sources' parsers at construction.
/// </summary>
internal sealed class IndexerProxy(AtlasSourcesProvider sources, Func<AtlasSources?, IIndexer> build) : IIndexer
{
    // two first runs at once share one build: exactly one Indexer
    private readonly SharedBuild<IIndexer> _inner =
        new(async buildCt => build(await sources.GetAsync(buildCt).ConfigureAwait(false)));

    public async Task<IndexRun> IndexAsync(IndexRequest request, ChangeContext ctx, CancellationToken ct)
    {
        var inner = await _inner.GetAsync(ct).ConfigureAwait(false);
        return await inner.IndexAsync(request, ctx, ct).ConfigureAwait(false);
    }
}
