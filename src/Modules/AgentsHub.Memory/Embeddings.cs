using AgentsHub.Storage;

namespace AgentsHub.Memory;

/// <summary>Memory's side of embeddings (D70, D97): Search reads and writes vectors only through this, never the table.</summary>
public interface IFactEmbeddingStore
{
    /// <summary>Live facts with no vector for <paramref name="model"/> or a stale one, oldest first. A skipped fact is not pending until its text changes.</summary>
    Task<IReadOnlyList<PendingEmbedding>> PendingAsync(string model, int limit, CancellationToken ct);

    /// <summary>Stores vectors (float32 BLOBs) through the writer; derived rows, not in the change log.</summary>
    Task SaveAsync(string model, IReadOnlyList<(PendingEmbedding Fact, ReadOnlyMemory<float> Vector)> vectors,
        ChangeContext ctx,
        CancellationToken ct);

    /// <summary>Records a row with no vector, so these facts are not retried until their text changes.</summary>
    Task SkipAsync(string model, IReadOnlyList<PendingEmbedding> facts, ChangeContext ctx, CancellationToken ct);

    /// <summary>Every stored vector of live facts, by fact id. Skipped facts and rows of the wrong length are left out.</summary>
    Task<IReadOnlyList<StoredVector>> AllAsync(string model, CancellationToken ct);

    Task<DateTimeOffset?> NewestAsync(string model, CancellationToken ct);

    /// <summary>Cheap to read on every search: changes when a vector is written or removed, or a fact is retired (a fact is never un-retired).</summary>
    Task<EmbeddingVersion> VersionAsync(string model, CancellationToken ct);
}

/// <summary>The version of one model's vectors; equal versions mean the same vectors.</summary>
/// <remarks>Except an in-place re-embedding within one millisecond. It may cause a rebuild that was not needed, never miss one.</remarks>
public sealed record EmbeddingVersion(DateTimeOffset? NewestEmbeddedAt, int RetiredFacts, int Rows)
{
    public static EmbeddingVersion None { get; } = new(null, 0, 0);
}