using System.Security.Cryptography;
using System.Text;

namespace AgentsHub.Search.Embeddings;

/// <summary>The embedding model in use; <c>Name</c> includes the version.</summary>
public sealed record EmbeddingModelInfo(string Name, int Dimensions, int MaxInputTokens);

/// <summary>Retrieval models embed a question and a stored text differently; the worker puts the role's prefix before the text.</summary>
public enum EmbedRole
{
    /// <summary>A stored text. The default, also for a request without a role.</summary>
    Passage,

    /// <summary>A search query.</summary>
    Query
}

/// <summary>A local embedding model (D97): no implementation may call a network.</summary>
public interface IEmbeddingModel
{
    EmbeddingModelInfo Info { get; }

    /// <summary>One L2-normalised vector of <see cref="EmbeddingModelInfo.Dimensions"/> values per text, in input order.</summary>
    Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
        CancellationToken ct);
}

/// <summary>
/// Per-model preparation: the prefix of each role (put before the text as is, before truncation, so it counts towards the input limit)
/// and how token vectors are pooled.
/// </summary>
public sealed record EmbeddingRecipe(
    string Pooling = EmbeddingRecipe.MeanPooling,
    string QueryPrefix = "",
    string PassagePrefix = "")
{
    public const string MeanPooling = "mean";
    public const string ClsPooling = "cls";
    public const string LastPooling = "last";

    public static EmbeddingRecipe Default { get; } = new();

    public string Apply(EmbedRole role, string text)
    {
        return role switch
        {
            EmbedRole.Query => QueryPrefix + text,
            EmbedRole.Passage => PassagePrefix + text,
            _ => throw new ArgumentOutOfRangeException(nameof(role), role, "not a role")
        };
    }

    /// <summary>
    /// The model's name in the store and the vector files: <paramref name="modelName"/> for the default recipe, else the name plus a hash of the recipe,
    /// so that changing the pooling or a prefix re-embeds everything. Core and worker must form it alike.
    /// </summary>
    public string KeyFor(string modelName)
    {
        ArgumentNullException.ThrowIfNull(modelName);
        if (this == Default)
            return modelName;
        var recipe = string.Join('\n', $"pooling={Pooling}", $"query={QueryPrefix}", $"passage={PassagePrefix}");
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(recipe));
        return $"{modelName}#{Convert.ToHexStringLower(hash.AsSpan(0, 4))}";
    }
}

/// <summary>Whether embedding must pause (D97).</summary>
public interface IEcoSignal
{
    bool Paused { get; }

    EcoState? State => null;
}

/// <summary>A power mode (<c>normal</c>, <c>eco</c>, <c>emergency</c>); <c>Until</c> null = until the flag changes.</summary>
public sealed record EcoState(string Mode, DateTimeOffset? Until, DateTimeOffset? Since = null);

/// <summary><c>Score</c> is the cosine to the query vector: higher is better.</summary>
public sealed record VectorHit(long FactId, float Score);

/// <summary>Exact search over the stored vectors (D70): the top k equal a float32 brute force.</summary>
/// <remarks>
/// It knows no project scope or liveness beyond what <c>AllAsync</c> returned at its last build: callers scope the hits
/// and drop retired facts themselves.
/// </remarks>
public interface IVectorIndex
{
    Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k, CancellationToken ct);

    /// <summary>Searches the rows of <paramref name="orgIds"/> only, filtered before the top k is taken. Null = every organisation; empty = none.</summary>
    Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k, IReadOnlyCollection<long>? orgIds,
        CancellationToken ct);

    /// <summary>How many vectors are stored for the model, retired facts' included. Builds no file, so an empty index need not wake the worker.</summary>
    Task<int> CountAsync(CancellationToken ct);

    /// <summary>Marks the derived matrix stale; the next search rebuilds it. Safe during a search.</summary>
    void Invalidate();
}

/// <summary>One refresh batch. A skipped fact is not retried until its text changes.</summary>
public sealed record EmbedBatch(int Embedded, IReadOnlyList<SkippedFact> Skipped, bool Paused)
{
    public static EmbedBatch PausedBatch { get; } = new(0, [], true);
    public static EmbedBatch Empty { get; } = new(0, [], false);
}

public sealed record SkippedFact(long FactId, string Reason);

/// <summary>Keeps the facts' vectors in step with the facts: embeds new and changed facts in batches, pauses on <see cref="IEcoSignal.Paused"/>.</summary>
public interface IEmbeddingRefresh
{
    /// <summary>Returns how many facts were embedded (0 when paused or none pending).</summary>
    Task<int> RunOnceAsync(int batch, CancellationToken ct);

    Task<EmbedBatch> RunBatchAsync(int batch, CancellationToken ct);

    Task<int> PendingAsync(CancellationToken ct);
}

/// <summary>A pair of facts close in meaning (D96).</summary>
public sealed record SimilarPair(long FactA, long FactB, float Score);

/// <summary>The model cannot answer now. Every <see cref="IEmbeddingModel"/> throws this, and only this, for that case.</summary>
public sealed class EmbeddingUnavailableException(string message, Exception? inner = null) : Exception(message, inner);