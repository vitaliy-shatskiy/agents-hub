using AgentsHub.Search.Embeddings;

namespace AgentsHub.Search.Tests;

public sealed partial class HybridSearchTests
{
    private sealed class StalledQueries(TopicModel inner) : IEmbeddingModel
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public EmbeddingModelInfo Info => inner.Info;

        public async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
            CancellationToken ct)
        {
            if (role != EmbedRole.Query)
                return await inner.EmbedAsync(texts, role, ct);
            Asked.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("unreachable");
        }
    }

    private sealed class StubIndex(Func<IReadOnlyList<VectorHit>> hits) : IVectorIndex
    {
        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k, CancellationToken ct)
        {
            return Task.FromResult(hits());
        }

        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k,
            IReadOnlyCollection<long>? orgIds, CancellationToken ct)
        {
            return Task.FromResult(hits());
        }

        public Task<int> CountAsync(CancellationToken ct)
        {
            return Task.FromResult(hits().Count);
        }

        public void Invalidate()
        {
        }
    }
}
