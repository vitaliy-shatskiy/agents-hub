using AgentsHub.Atlas;
using AgentsHub.Core;
using AgentsHub.Graph.Indexing;
using AgentsHub.Storage;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A build that threw is built again; two first runs share one Indexer.</summary>
public sealed class AtlasSourcesProviderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetAsync_BuildThrewOnce_TheNextReadBuildsAgainAndKeepsIt()
    {
        var builds = 0;
        var provider = new AtlasSourcesProvider(_ => ++builds == 1
            ? Task.FromException<AtlasSources?>(new InvalidOperationException("the database is not readable yet"))
            : Task.FromResult<AtlasSources?>(null));

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetAsync(Ct));
        Assert.Null(await provider.GetAsync(Ct));
        Assert.Null(await provider.GetAsync(Ct));

        Assert.Equal(2, builds);
    }

    [Fact]
    public async Task IndexAsync_TwoFirstRunsAtOnce_BothGoToOneInnerIndexer()
    {
        using var sources = new SemaphoreSlim(0);
        var built = new List<CountingIndexer>();
        var proxy = new IndexerProxy(new AtlasSourcesProvider(async _ =>
        {
            await sources.WaitAsync(Ct);
            return null;
        }), _ =>
        {
            var indexer = new CountingIndexer();
            lock (built)
                built.Add(indexer);
            return indexer;
        });

        var first = proxy.IndexAsync(new IndexRequest([]), ChangeContext.Owner, Ct);
        var second = proxy.IndexAsync(new IndexRequest([]), ChangeContext.Owner, Ct);
        sources.Release();
        await Task.WhenAll(first, second);

        Assert.Equal(2, Assert.Single(built).Runs);
    }

    private sealed class CountingIndexer : IIndexer
    {
        private int _runs;

        public int Runs => Volatile.Read(ref _runs);

        public Task<IndexRun> IndexAsync(IndexRequest request, ChangeContext ctx, CancellationToken ct)
        {
            Interlocked.Increment(ref _runs);
            return Task.FromResult(new IndexRun(0, 0, 0, [], []));
        }
    }
}
