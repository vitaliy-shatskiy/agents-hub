using AgentsHub.Search.Embeddings;

namespace AgentsHub.Core.Embedding;

/// <summary>
///     The embedding model as <c>find</c> sees it: a query never fails a find and never waits long.
///     <list type="bullet">
///         <item>While the eco signal pauses (D97) the query is not embedded and no worker is started.</item>
///         <item>
///             Otherwise the query gets <see cref="EmbeddingConfig.QueryTimeout" /> in all; a timeout does not count
///             against the worker, and a start it began goes on to ready.
///         </item>
///         <item>
///             Every model failure reads as <see cref="EmbeddingUnavailableException" /> and find goes on without
///             vectors; one log line per cause until a query is embedded again.
///         </item>
///     </list>
/// </summary>
public sealed partial class QueryEmbeddingModel(
    WorkerEmbeddingModel inner,
    IEcoSignal eco,
    EmbeddingConfig config,
    ILogger<QueryEmbeddingModel> log)
    : IEmbeddingModel
{
    private readonly Lock _lock = new();
    private string? _cause;

    public EmbeddingModelInfo Info => inner.Info;

    public async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
        CancellationToken ct)
    {
        if (eco.Paused)
            throw Unavailable("emergency",
                "emergency mode (or an unreadable power-mode flag): queries are answered without vectors and no embedding worker is started");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(config.QueryTimeout);
        IReadOnlyList<ReadOnlyMemory<float>> vectors;
        try
        {
            vectors = await inner.EmbedAsync(texts, role, config.QueryTimeout, false, limit.Token);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            throw ex switch
            {
                EmbeddingUnavailableException => Unavailable("unavailable", ex.Message),
                OperationCanceledException or TimeoutException => Unavailable("timeout",
                    $"the query was not embedded within {config.QueryTimeout.TotalSeconds:0.#} s (Embedding:QueryTimeoutSeconds)"),
                _ => Unavailable("failed", $"the query could not be embedded: {ex.Message}")
            };
        }

        lock (_lock)
        {
            _cause = null;
        }

        return vectors;
    }

    private EmbeddingUnavailableException Unavailable(string cause, string reason)
    {
        bool first;
        lock (_lock)
        {
            first = _cause != cause;
            _cause = cause;
        }

        if (first)
            LogWithoutVectors(log, reason);
        return new EmbeddingUnavailableException(reason);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "query embedding unavailable: {Reason}")]
    static partial void LogWithoutVectors(ILogger log, string reason);
}