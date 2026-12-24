using System.Globalization;
using AgentsHub.Search.Embeddings;

namespace AgentsHub.Worker.Indexer;

internal enum PoolingKind
{
    Mean,

    Cls,

    // decoder models (Qwen3-Embedding)
    Last
}

/// <summary>
/// Read from the command line only (--Embedding:Key=value, as the core forwards them), never appsettings or the
/// environment, so nothing but the parent decides what the worker loads or where it listens.
/// </summary>
internal sealed record WorkerOptions(
    string PipeName,
    string? ModelDir,
    string? ModelName = null,
    int Dimensions = 0,
    int MaxInputTokens = 512,
    PoolingKind Pooling = PoolingKind.Mean,
    bool Lowercase = true,
    int Threads = 2,
    int BatchSize = 32,
    int MaxBatchChars = 400_000,
    int MaxWaitingCalls = 4,
    bool WatchParent = false,
    string QueryPrefix = "",
    string PassagePrefix = "")
{
    public const string DefaultPipe = "agents-hub.indexer";

    /// <summary>The longest prefix: a model's instruction, not a text.</summary>
    public const int MaxPrefix = 200;

    public EmbeddingRecipe Recipe => new(Pooling switch
    {
        PoolingKind.Cls => EmbeddingRecipe.ClsPooling,
        PoolingKind.Last => EmbeddingRecipe.LastPooling,
        _ => EmbeddingRecipe.MeanPooling
    }, QueryPrefix, PassagePrefix);

    /// <exception cref="EmbeddingUnavailableException">A value that does not parse or is out of range.</exception>
    public static WorkerOptions From(IConfiguration configuration)
    {
        var e = configuration.GetSection("Embedding");
        return new WorkerOptions(
            e["WorkerPipe"] is { Length: > 0 } pipe ? pipe : DefaultPipe,
            e["ModelDir"] is { Length: > 0 } dir ? dir : null,
            e["ModelName"] is { Length: > 0 } name ? name : null,
            Number(e, "Dimensions", 0, 0, 65536),
            Number(e, "MaxInputTokens", 512, 8, 65536),
            (e["Pooling"] ?? "mean").Trim().ToUpperInvariant() switch
            {
                "MEAN" or "" => PoolingKind.Mean,
                "CLS" => PoolingKind.Cls,
                "LAST" => PoolingKind.Last,
                var other => throw new EmbeddingUnavailableException(
                    $"Embedding:Pooling '{other}' is not mean or cls or last")
            },
            Flag(e, "Lowercase", true),
            Number(e, "Threads", 2, 1, 64),
            Number(e, "BatchSize", 32, 1, 1024),
            Number(e, "MaxBatchChars", 400_000, 1000, 16_000_000),
            Number(e, "MaxWaitingCalls", 4, 1, 1024),
            Flag(e, "WatchParent", false),
            Prefix(e, "QueryPrefix"),
            Prefix(e, "PassagePrefix"));
    }

    private static int Number(IConfiguration e, string key, int fallback, int min, int max)
    {
        return e[key] is not { Length: > 0 } value
            ? fallback
            : int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max
                ? n
                : throw new EmbeddingUnavailableException(
                    $"Embedding:{key} '{value}' is not a whole number from {min} to {max}");
    }

    // spaces are kept ("query: " ends in one); a line feed is allowed (Qwen3-Embedding's instruction), no other
    // control character
    private static string Prefix(IConfiguration e, string key)
    {
        return e[key] is not { } value ? ""
            : value.Length <= MaxPrefix && !value.Any(c => char.IsControl(c) && c != '\n') ? value
            : throw new EmbeddingUnavailableException(
                $"Embedding:{key} is longer than {MaxPrefix} characters or holds a control character");
    }

    private static bool Flag(IConfiguration e, string key, bool fallback)
    {
        return e[key] is not { Length: > 0 } value ? fallback
            : bool.TryParse(value, out var on) ? on
            : throw new EmbeddingUnavailableException($"Embedding:{key} '{value}' is not true or false");
    }
}