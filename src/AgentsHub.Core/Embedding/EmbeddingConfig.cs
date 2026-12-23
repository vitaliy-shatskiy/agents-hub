using System.Globalization;
using AgentsHub.Search.Embeddings;

namespace AgentsHub.Core.Embedding;

/// <summary>
///     The embedding model and worker configuration (D6, D97), read once at start. Off unless <c>Embedding:Enabled</c> is
///     <c>true</c>, which needs <c>Search:Enabled</c>: then nothing is built, started or opened. Keys under
///     <c>Embedding:</c>:
///     <list type="bullet">
///         <item><c>ModelDir</c> - local model directory (<c>model.onnx</c> and a tokenizer file); missing is "embedding unavailable";</item>
///         <item>
///             <c>ModelName</c>, <c>Dimensions</c> (0 = as the model says), <c>MaxInputTokens</c>, <c>Pooling</c>
///             (<c>mean</c>, <c>cls</c> or <c>last</c>), <c>Lowercase</c>, <c>QueryPrefix</c>, <c>PassagePrefix</c>; a change of
///             pooling or a prefix re-embeds every fact (<see cref="ModelKey" />);
///         </item>
///         <item><c>WorkerPath</c>, <c>WorkerPipePrefix</c> - the worker executable and its pipe name prefix;</item>
///         <item><c>Threads</c>, <c>BatchSize</c>, <c>MaxBatchChars</c> - CPU and batch ceilings;</item>
///         <item>
///             <c>CallTimeoutSeconds</c>, <c>QueryTimeoutSeconds</c>, <c>RecycleAfterTimeouts</c>, <c>ReadySeconds</c>,
///             <c>IdleStopMinutes</c> - worker timing;
///         </item>
///         <item><c>RefreshMinutes</c> (0 = only the <c>embed</c> job embeds);</item>
///         <item><c>PowerFlagPath</c> - power-mode flag file (D97): emergency or unreadable pauses bulk embedding.</item>
///     </list>
///     Environment variables in paths are expanded.
/// </summary>
public sealed record EmbeddingConfig(
    bool Enabled,
    string? ModelDir,
    string ModelName,
    int Dimensions,
    int MaxInputTokens,
    string Pooling,
    bool Lowercase,
    string WorkerPath,
    string PipePrefix,
    int Threads,
    int BatchSize,
    int MaxBatchChars,
    TimeSpan CallTimeout,
    TimeSpan Ready,
    TimeSpan IdleStop,
    TimeSpan RefreshEvery,
    string? PowerFlagPath,
    string DataDir)
{
    public const string DefaultPipe = "agents-hub.indexer";
    public const string WorkerFile = "AgentsHub.Worker.Indexer.exe";

    /// <summary>The name of a model whose directory is not configured: no worker ever serves it.</summary>
    public const string NoModel = "unconfigured";

    public const int DefaultQueryTimeoutSeconds = 2;

    /// <summary>The CLI gives up after 5 s and the rest of the reply needs time, so a query's vector gets at most 3.</summary>
    public const int MaxQueryTimeoutSeconds = 3;

    /// <summary>The longest prefix: a model's instruction, not a text.</summary>
    public const int MaxPrefix = 200;

    public static EmbeddingConfig None { get; } = new(false, null, NoModel, 0, 512, "mean", true, "", DefaultPipe, 2,
        32, 400_000,
        TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(10), TimeSpan.Zero, null, "");

    /// <summary>All a find waits for its query's vector: a worker start, a bulk batch ahead of it, the call.</summary>
    public TimeSpan QueryTimeout { get; init; } = TimeSpan.FromSeconds(DefaultQueryTimeoutSeconds);

    /// <summary>How long a connect to the worker's pipe may take (no config key).</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Bulk calls in a row without an answer in time before the worker is taken for hung and recycled.</summary>
    public int RecycleAfterTimeouts { get; init; } = 3;

    /// <summary>Put before a find's text by the worker (e5: <c>query: </c>).</summary>
    public string QueryPrefix { get; init; } = "";

    /// <summary>Put before a fact's text by the worker (e5: <c>passage: </c>).</summary>
    public string PassagePrefix { get; init; } = "";

    /// <summary>The pooling and the prefixes.</summary>
    public EmbeddingRecipe Recipe => new(Pooling, QueryPrefix, PassagePrefix);

    /// <summary>The model's name in the store and vector files; a non-default recipe adds its hash.</summary>
    public string ModelKey => Recipe.KeyFor(ModelName);

    /// <param name="dataDir">The directory of the hub's database: the vector files go to its <c>vectors</c> subdirectory.</param>
    /// <exception cref="InvalidOperationException">
    ///     A value that does not parse or is out of range, or the switch without
    ///     <c>Search:Enabled</c>: the hub does not start on a config it would misread. A missing model is not such a value.
    /// </exception>
    public static EmbeddingConfig From(IConfiguration configuration, HubFeatures features, string dataDir)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(features);
        var e = configuration.GetSection("Embedding");
        if (!Flag(e, "Enabled", false))
            return None;
        if (!features.Search)
            throw Bad("Embedding:Enabled needs Search:Enabled: the vectors are the search's");
        var dir = e["ModelDir"] is { Length: > 0 } d ? Environment.ExpandEnvironmentVariables(d) : null;
        var name = e["ModelName"] is { Length: > 0 } n ? n
            : dir is not null && Path.GetFileName(Path.TrimEndingDirectorySeparator(dir)) is { Length: > 0 } leaf ? leaf
            : NoModel;
        var pooling = (e["Pooling"] ?? "mean").Trim().ToUpperInvariant() switch
        {
            "MEAN" or "" => "mean",
            "CLS" => "cls",
            "LAST" => "last",
            _ => throw Bad($"Embedding:Pooling '{e["Pooling"]}' is not mean or cls or last")
        };
        return new EmbeddingConfig(true, dir, name,
            Number(e, "Dimensions", 0, 0, 65536),
            Number(e, "MaxInputTokens", 512, 8, 65536),
            pooling,
            Flag(e, "Lowercase", true),
            Path.GetFullPath(e["WorkerPath"] is { Length: > 0 } w
                ? Environment.ExpandEnvironmentVariables(w)
                : Path.Combine(AppContext.BaseDirectory, WorkerFile)),
            e["WorkerPipePrefix"] is { Length: > 0 } pipe ? pipe : DefaultPipe,
            Number(e, "Threads", 2, 1, 64),
            // 8, not 32: the model's activations grow with the batch
            Number(e, "BatchSize", 8, 1, 1024),
            Number(e, "MaxBatchChars", 400_000, 1000, 16_000_000),
            TimeSpan.FromSeconds(Number(e, "CallTimeoutSeconds", 120, 1, 3600)),
            TimeSpan.FromSeconds(Number(e, "ReadySeconds", 60, 1, 600)),
            TimeSpan.FromMinutes(Number(e, "IdleStopMinutes", 10, 1, 1440)),
            TimeSpan.FromMinutes(Number(e, "RefreshMinutes", 5, 0, 1440)),
            e["PowerFlagPath"] is { Length: > 0 } flag
                ? Path.GetFullPath(Environment.ExpandEnvironmentVariables(flag))
                : null,
            dataDir)
        {
            QueryTimeout = TimeSpan.FromSeconds(Number(e, "QueryTimeoutSeconds", DefaultQueryTimeoutSeconds, 1,
                MaxQueryTimeoutSeconds)),
            RecycleAfterTimeouts = Number(e, "RecycleAfterTimeouts", 3, 1, 100),
            QueryPrefix = Prefix(e, "QueryPrefix"),
            PassagePrefix = Prefix(e, "PassagePrefix")
        };
    }

    /// <summary>The worker's command line: everything it is told; it reads nothing else.</summary>
    public IReadOnlyList<string> WorkerArguments(string pipe)
    {
        return
        [
            $"--Embedding:WorkerPipe={pipe}",
            $"--Embedding:ModelDir={ModelDir}",
            $"--Embedding:ModelName={ModelName}",
            string.Create(CultureInfo.InvariantCulture, $"--Embedding:Dimensions={Dimensions}"),
            string.Create(CultureInfo.InvariantCulture, $"--Embedding:MaxInputTokens={MaxInputTokens}"),
            $"--Embedding:Pooling={Pooling}",
            $"--Embedding:Lowercase={(Lowercase ? "true" : "false")}",
            $"--Embedding:QueryPrefix={QueryPrefix}",
            $"--Embedding:PassagePrefix={PassagePrefix}",
            string.Create(CultureInfo.InvariantCulture, $"--Embedding:Threads={Threads}"),
            string.Create(CultureInfo.InvariantCulture, $"--Embedding:BatchSize={BatchSize}"),
            string.Create(CultureInfo.InvariantCulture, $"--Embedding:MaxBatchChars={MaxBatchChars}"),
            "--Embedding:WatchParent=true"
        ];
    }

    private static int Number(IConfiguration e, string key, int fallback, int min, int max)
    {
        return e[key] is not { Length: > 0 } value
            ? fallback
            : int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max
                ? n
                : throw Bad($"Embedding:{key} '{value}' is not a whole number from {min} to {max}");
    }

    /// <summary>The prefix as given, spaces kept: <c>query: </c> ends in one.</summary>
    private static string Prefix(IConfiguration e, string key)
    {
        return e[key] is not { } value ? ""
            : value.Length <= MaxPrefix && !value.Any(c => char.IsControl(c) && c != '\n') ? value
            : throw Bad($"Embedding:{key} is longer than {MaxPrefix} characters or holds a control character");
    }

    private static bool Flag(IConfiguration e, string key, bool fallback)
    {
        return e[key] is not { Length: > 0 } value ? fallback
            : bool.TryParse(value, out var on) ? on
            : throw Bad($"Embedding:{key} '{value}' is not true or false");
    }

    private static InvalidOperationException Bad(string message)
    {
        return new InvalidOperationException($"machine config: {message}");
    }
}