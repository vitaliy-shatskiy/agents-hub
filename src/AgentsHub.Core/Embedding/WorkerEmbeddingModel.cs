using System.Globalization;
using System.IO.Pipes;
using System.Security.Principal;
using AgentsHub.Search.Embeddings;
using Grpc.Core;
using Grpc.Net.Client;
using Wire = AgentsHub.Contracts;

namespace AgentsHub.Core.Embedding;

/// <summary>
///     The embedding model as the core sees it (D6, D97): the <c>Embedder</c> service of the Indexer worker over the named
///     pipe of
///     the process the activator started - nothing here reaches further than that pipe. A pipe is used only when its
///     server is that
///     process (by process id) and belongs to the core's own account, so a process that took a pipe name gets no text.
///     Texts go in calls of
///     at most <see cref="EmbeddingConfig.BatchSize" /> texts and <see cref="EmbeddingConfig.MaxBatchChars" /> characters;
///     a single longer
///     text is cut to that many characters (the model reads its first <see cref="EmbeddingModelInfo.MaxInputTokens" />
///     tokens at most).
///     Every call is awaited, with a deadline: no thread of the core waits on the model.
///     <para>
///         A worker that cannot be reached or started, speaks another protocol version or serves another model than the
///         configured one
///         is <see cref="EmbeddingUnavailableException" /> (the refresh keeps its facts pending). A call the worker failed
///         or did not finish in
///         time is an ordinary failure of those texts; timeouts in a row recycle the worker (
///         <see cref="WorkerActivator.TimedOutAsync" />). A
///         vector the worker could not make arrives empty, in its place: the refresh skips that fact and keeps the others.
///         The query path
///         wraps this model (<see cref="QueryEmbeddingModel" />) so that find never fails on it.
///     </para>
/// </summary>
public sealed class WorkerEmbeddingModel : IEmbeddingModel, IDisposable
{
    private const int UnknownDimensions = 4096;
    private static readonly TimeSpan InfoTimeout = TimeSpan.FromSeconds(10);

    private readonly WorkerActivator _activator;
    private readonly EmbeddingConfig _config;
    private readonly Lock _lock = new();
    private Connection? _connection;
    private EmbeddingModelInfo _info;

    public WorkerEmbeddingModel(WorkerActivator activator, EmbeddingConfig config)
    {
        _activator = activator;
        _config = config;
        _info = new EmbeddingModelInfo(config.ModelKey, config.Dimensions, config.MaxInputTokens);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _connection?.Dispose();
        }
    }

    /// <summary>
    ///     The configured model's key (<see cref="EmbeddingConfig.ModelKey" />: its name, and its recipe unless the default);
    ///     the vector size and input limit are the worker's once it has answered (0 values before that when
    ///     <c>Embedding:Dimensions</c> is unset).
    /// </summary>
    public EmbeddingModelInfo Info => Volatile.Read(ref _info);

    /// <summary>
    ///     The bulk path: each call within <see cref="EmbeddingConfig.CallTimeout" />; a timeout counts towards recycling
    ///     the worker.
    /// </summary>
    public Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
        CancellationToken ct)
    {
        return EmbedAsync(texts, role, _config.CallTimeout, true, ct);
    }

    /// <param name="countTimeouts">
    ///     Whether a call that runs out of time counts towards recycling the worker: a short query deadline
    ///     says nothing about a hung worker.
    /// </param>
    internal async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
        TimeSpan timeout, bool countTimeouts,
        CancellationToken ct)
    {
        var vectors = new List<ReadOnlyMemory<float>>(texts.Count);
        foreach (var call in Calls(texts))
            vectors.AddRange(await CallAsync(call, role, timeout, countTimeouts, ct));
        return vectors;
    }

    /// <summary>The texts in input order, cut into calls within the two ceilings.</summary>
    internal IEnumerable<IReadOnlyList<string>> Calls(IReadOnlyList<string> texts)
    {
        var call = new List<string>();
        var chars = 0;
        foreach (var raw in texts)
        {
            var text = Cut(raw, _config.MaxBatchChars);
            if (call.Count == _config.BatchSize || (call.Count > 0 && chars + text.Length > _config.MaxBatchChars))
            {
                yield return call;
                call = [];
                chars = 0;
            }

            call.Add(text);
            chars += text.Length;
        }

        if (call.Count > 0)
            yield return call;
    }

    private static string Cut(string text, int max)
    {
        if (text.Length <= max)
            return text;
        return text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)];
    }

    private async Task<IReadOnlyList<ReadOnlyMemory<float>>> CallAsync(IReadOnlyList<string> texts, EmbedRole role,
        TimeSpan timeout, bool countTimeouts,
        CancellationToken ct)
    {
        using var lease = await _activator.UseAsync(ct);
        var connection = ConnectionFor(lease);
        try
        {
            if (!connection.Verified)
                await VerifyAsync(connection, ct);
            var request = new Wire.EmbedRequest
            { Role = role == EmbedRole.Query ? Wire.EmbedTextRole.Query : Wire.EmbedTextRole.Passage };
            request.Texts.AddRange(texts);
            var reply = await connection.Client.EmbedAsync(request, deadline: TimeProvider.System.GetUtcNow().UtcDateTime + timeout,
                cancellationToken: ct);
            if (!string.Equals(reply.Model, _config.ModelKey, StringComparison.Ordinal))
            {
                connection.Verified = false;
                throw new EmbeddingUnavailableException(
                    $"the embedding worker answered with model '{reply.Model}', this hub is configured for '{_config.ModelKey}'");
            }

            if (reply.Vectors.Count != texts.Count)
                throw new InvalidOperationException(
                    $"the embedding worker returned {reply.Vectors.Count} vectors for {texts.Count} texts");
            _activator.Succeeded();
            return [.. reply.Vectors.Select(v => (ReadOnlyMemory<float>)v.Values.ToArray())];
        }
        catch (RpcException ex) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException("the call to the embedding worker was cancelled", ex, ct);
        }
        catch (RpcException ex)
        {
            connection.Verified = false;
            if (ex.StatusCode == StatusCode.DeadlineExceeded)
            {
                if (countTimeouts)
                    await _activator.TimedOutAsync(lease);
                throw new TimeoutException(
                    $"the embedding worker did not answer {texts.Count} texts within {timeout.TotalSeconds:0.#} s", ex);
            }

            // no connection (the pipe vanished, or its server is not our worker): no worker
            if (ex.StatusCode == StatusCode.Internal && ex.Status.DebugException is HttpRequestException)
                throw new EmbeddingUnavailableException(
                    $"the embedding worker cannot be reached on its pipe: {ex.Status.DebugException.Message}", ex);
            throw ex.StatusCode switch
            {
                StatusCode.Unavailable or StatusCode.ResourceExhausted or StatusCode.Unimplemented
                    or StatusCode.PermissionDenied or StatusCode.Cancelled =>
                    new EmbeddingUnavailableException(
                        $"the embedding worker cannot answer now ({ex.StatusCode}: {ex.Status.Detail})", ex),
                _ => new InvalidOperationException($"the embedding worker failed ({ex.StatusCode}: {ex.Status.Detail})",
                    ex)
            };
        }
    }

    /// <summary>
    ///     The channel to the lease's worker: a new process gets a new channel, which checks its server's process id, and must
    ///     say
    ///     who it is again.
    /// </summary>
    private Connection ConnectionFor(WorkerLease lease)
    {
        lock (_lock)
        {
            if (_connection is { } c && c.Generation == lease.Generation)
                return c;
            _connection?.Dispose();
            _connection = new Connection(lease, MaxReply(), _config.ConnectTimeout);
            return _connection;
        }
    }

    /// <summary>The largest reply a call can need: every vector of a full call, at 4 bytes a value, with room for the framing.</summary>
    private int MaxReply()
    {
        return (_config.BatchSize * (Info.Dimensions > 0 ? Info.Dimensions : UnknownDimensions) * 5) + (64 * 1024);
    }

    /// <summary>The worker says who it is before it gets a text: the protocol version, the model, the vector size.</summary>
    private async Task VerifyAsync(Connection connection, CancellationToken ct)
    {
        var info = await connection.Client.InfoAsync(new Wire.EmbedInfoRequest(),
            deadline: TimeProvider.System.GetUtcNow().UtcDateTime + InfoTimeout, cancellationToken: ct);
        if (info.Protocol != EmbedderProtocol.Version)
            throw new EmbeddingUnavailableException(
                $"the embedding worker speaks Embedder protocol {info.Protocol}, this hub {EmbedderProtocol.Version}: deploy the core and the worker from one build");
        // the key carries the prefixes and the pooling: a worker started with other ones is another model
        if (!string.Equals(info.Model, _config.ModelKey, StringComparison.Ordinal))
            throw new EmbeddingUnavailableException(
                $"the embedding worker serves model '{info.Model}', this hub is configured for '{_config.ModelKey}'");
        if (info.Dimensions <= 0 || (_config.Dimensions != 0 && info.Dimensions != _config.Dimensions))
            throw new EmbeddingUnavailableException(
                $"the embedding worker's model gives vectors of {info.Dimensions} values, Embedding:Dimensions says {_config.Dimensions}");
        Volatile.Write(ref _info, new EmbeddingModelInfo(_config.ModelKey, info.Dimensions, info.MaxInputTokens));
        connection.Verified = true;
    }

    private static async ValueTask<Stream> ConnectAsync(string pipe, int expectedPid, TimeSpan connectTimeout,
        CancellationToken ct)
    {
        // the pipe's owner must be this account (CurrentUserOnly); the worker learns who calls and gets nothing else
        var stream = new NamedPipeClientStream(".", pipe, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
            TokenImpersonationLevel.Identification);
        try
        {
            await stream.ConnectAsync(connectTimeout, ct);
            // and its server must be the process the activator started, never another that opened a pipe of that name
            if (WorkerPipes.ServerProcessId(stream) is not { } server || server != expectedPid)
                throw new IOException(
                    $"the pipe {pipe} is served by process {WorkerPipes.ServerProcessId(stream)?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}, not the embedding worker {expectedPid}");
            return stream;
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    /// <summary>A channel to one worker process.</summary>
    private sealed class Connection : IDisposable
    {
        private readonly GrpcChannel _channel;
        public volatile bool Verified;

        public Connection(WorkerLease lease, int maxReply, TimeSpan connectTimeout)
        {
            Generation = lease.Generation;
            var pipe = lease.Pipe;
            var pid = lease.ProcessId;
            _channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions
            {
                HttpHandler = new SocketsHttpHandler
                { ConnectCallback = (_, ct) => ConnectAsync(pipe, pid, connectTimeout, ct) },
                DisposeHttpClient = true,
                MaxReceiveMessageSize = maxReply
            });
            Client = new Wire.Embedder.EmbedderClient(_channel);
        }

        public int Generation { get; }
        public Wire.Embedder.EmbedderClient Client { get; }

        public void Dispose()
        {
            _channel.Dispose();
        }
    }
}