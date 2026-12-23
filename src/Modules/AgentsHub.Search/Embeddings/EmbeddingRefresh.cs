using System.Globalization;
using AgentsHub.Memory;
using AgentsHub.Storage;

namespace AgentsHub.Search.Embeddings;

/// <summary>
/// Keeps the facts' vectors in step with the facts (D70, D97) through Memory's store: new, changed and other-model facts are embedded
/// in batches, and a saved batch invalidates the vector index.
/// </summary>
/// <remarks>
/// A vector must have the model's size, finite values and length 1 within 1%. A fact that fails is skipped only after a probe text
/// embeds well and the fact fails again alone; if the probe fails the model is at fault, so nothing is skipped and the facts stay pending.
/// </remarks>
public sealed class EmbeddingRefresh(
    IFactEmbeddingStore store,
    IEmbeddingModel model,
    IEcoSignal eco,
    IVectorIndex? index = null) : IEmbeddingRefresh
{
    private const float NormTolerance = 0.01f;
    private const string Probe = "agents hub embedding probe";

    public async Task<int> RunOnceAsync(int batch, CancellationToken ct)
    {
        return (await RunBatchAsync(batch, ct).ConfigureAwait(false)).Embedded;
    }

    public async Task<EmbedBatch> RunBatchAsync(int batch, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batch);
        if (eco.Paused)
            return EmbedBatch.PausedBatch;
        var pending = await store.PendingAsync(model.Info.Name, batch, ct).ConfigureAwait(false);
        if (pending.Count == 0)
            return EmbedBatch.Empty;
        var results = await EmbedAsync(pending, ct).ConfigureAwait(false);
        var healthy = results.All(r => r.Vector is not null) || await ProbeAsync(ct).ConfigureAwait(false);
        if (healthy && results.Any(r => r.Vector is null))
        {
            // the model works: each failed fact gets one more call of its own (a batching glitch or a blip that just passed)
            var again = new List<(PendingEmbedding Fact, ReadOnlyMemory<float>? Vector, string? Error)>(results.Count);
            foreach (var r in results)
            {
                if (r.Vector is not null)
                {
                    again.Add(r);
                    continue;
                }

                var single = await TryEmbedAsync([r.Fact], ct).ConfigureAwait(false);
                again.Add(single.Vectors is { } v ? Check(r.Fact, v[0]) : (r.Fact, null, single.Error));
            }

            results = again;
        }

        var good = results.Where(r => r.Vector is not null).Select(r => (r.Fact, r.Vector!.Value)).ToList();
        var bad = results.Where(r => r.Vector is null).ToList();
        if (good.Count == 0 && !healthy)
            throw new InvalidOperationException(
                $"model {model.Info.Name} embedded none of {pending.Count} facts, nor a probe text: "
                + string.Join("; ", bad.Take(3).Select(b => $"F-{b.Fact.FactId}: {b.Error}")));
        if (good.Count > 0)
            try
            {
                await store.SaveAsync(model.Info.Name, good, ChangeContext.Hub, ct).ConfigureAwait(false);
            }
            finally
            {
                index?.Invalidate(); // also when the save failed after its commit: a rebuild too many costs less than a stale one
            }

        if (bad.Count > 0 && healthy)
            try
            {
                await store.SkipAsync(model.Info.Name, [.. bad.Select(b => b.Fact)], ChangeContext.Hub, ct)
                    .ConfigureAwait(false);
            }
            finally
            {
                index?.Invalidate(); // a skip row may replace a vector the index still holds
            }

        return new EmbedBatch(good.Count, healthy ? [.. bad.Select(b => new SkippedFact(b.Fact.FactId, b.Error!))] : [],
            false);
    }

    public async Task<int> PendingAsync(CancellationToken ct)
    {
        return (await store.PendingAsync(model.Info.Name, int.MaxValue, ct).ConfigureAwait(false)).Count;
    }

    private async Task<IReadOnlyList<(PendingEmbedding Fact, ReadOnlyMemory<float>? Vector, string? Error)>> EmbedAsync(
        IReadOnlyList<PendingEmbedding> pending,
        CancellationToken ct)
    {
        var whole = await TryEmbedAsync(pending, ct).ConfigureAwait(false);
        if (whole.Vectors is { } vectors)
            return [.. pending.Zip(vectors, (f, v) => Check(f, v))];
        if (pending.Count == 1)
            return [(pending[0], null, whole.Error)];
        var one = new List<(PendingEmbedding, ReadOnlyMemory<float>?, string?)>(pending.Count);
        foreach (var fact in pending)
        {
            var single = await TryEmbedAsync([fact], ct).ConfigureAwait(false);
            one.Add(single.Vectors is { } v ? Check(fact, v[0]) : (fact, null, single.Error));
        }

        return one;
    }

    private async Task<bool> ProbeAsync(CancellationToken ct)
    {
        var probe = new PendingEmbedding(0, Probe, "");
        var (vectors, _) = await TryEmbedAsync([probe], ct).ConfigureAwait(false);
        return vectors is not null && Check(probe, vectors[0]).Item2 is not null;
    }

    private async Task<(IReadOnlyList<ReadOnlyMemory<float>>? Vectors, string? Error)> TryEmbedAsync(
        IReadOnlyList<PendingEmbedding> facts, CancellationToken ct)
    {
        IReadOnlyList<ReadOnlyMemory<float>> vectors;
        try
        {
            vectors = await model.EmbedAsync([.. facts.Select(p => p.Text)], EmbedRole.Passage, ct)
                .ConfigureAwait(false);
        }
        // a model's own timeout is a failure, only the caller's cancellation stops; an unavailable model is no fact's fault: the run stops at once
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is not EmbeddingUnavailableException)
        {
            return (null, $"the model failed: {ex.Message}");
        }

        return vectors.Count == facts.Count
            ? (vectors, null)
            : (null, $"the model returned {vectors.Count} vectors for {facts.Count} texts");
    }

    private (PendingEmbedding, ReadOnlyMemory<float>?, string?) Check(PendingEmbedding fact,
        ReadOnlyMemory<float> vector)
    {
        var v = vector.Span;
        if (v.Length != model.Info.Dimensions)
            return (fact, null, $"{v.Length} values, the model has {model.Info.Dimensions}");
        var sum = 0d;
        foreach (var x in v)
        {
            if (!float.IsFinite(x))
                return (fact, null, "a value is not finite");
            sum += (double)x * x;
        }

        var norm = Math.Sqrt(sum);
        return Math.Abs(norm - 1) > NormTolerance
            ? (fact, null, string.Create(CultureInfo.InvariantCulture, $"not normalised (length {norm:0.###})"))
            : (fact, vector, null);
    }
}