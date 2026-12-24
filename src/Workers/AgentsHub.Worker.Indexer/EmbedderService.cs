using AgentsHub.Contracts;
using AgentsHub.Search.Embeddings;
using Grpc.Core;

namespace AgentsHub.Worker.Indexer;

/// <summary>
/// The model behind the worker's pipe (D6). Calls over the size or waiting limits are refused before the model is
/// touched, so memory does not grow with what the caller sends. A bad vector is answered as an empty one in its place.
/// </summary>
internal sealed class EmbedderService(IEmbeddingModel model, WorkerOptions options) : Embedder.EmbedderBase, IDisposable
{
    private readonly SemaphoreSlim _one = new(1, 1);
    private int _calls;

    public void Dispose()
    {
        _one.Dispose();
    }

    public override Task<EmbedInfoReply> Info(EmbedInfoRequest request, ServerCallContext context)
    {
        return Task.FromResult(Info());
    }

    public override Task<EmbedReply> Embed(EmbedRequest request, ServerCallContext context)
    {
        return EmbedAsync(request, context.CancellationToken);
    }

    internal EmbedInfoReply Info()
    {
        return new EmbedInfoReply
        {
            Model = model.Info.Name, Dimensions = model.Info.Dimensions, MaxInputTokens = model.Info.MaxInputTokens,
            Protocol = EmbedderProtocol.Version
        };
    }

    internal async Task<EmbedReply> EmbedAsync(EmbedRequest request, CancellationToken ct)
    {
        if (request.Texts.Count > options.BatchSize)
            throw new RpcException(new Status(StatusCode.ResourceExhausted,
                $"{request.Texts.Count} texts in one call, at most {options.BatchSize}"));
        var chars = request.Texts.Sum(t => (long)t.Length);
        if (chars > options.MaxBatchChars)
            throw new RpcException(new Status(StatusCode.ResourceExhausted,
                $"{chars} characters in one call, at most {options.MaxBatchChars}"));
        // before the call is counted: a refused call must not hold a place among the waiting ones
        var role = RoleOf(request.Role);
        // this call counts too: one runs, MaxWaitingCalls wait
        if (Interlocked.Increment(ref _calls) > options.MaxWaitingCalls + 1)
        {
            Interlocked.Decrement(ref _calls);
            throw new RpcException(new Status(StatusCode.ResourceExhausted,
                $"the model is busy: {options.MaxWaitingCalls} calls already wait"));
        }

        IReadOnlyList<ReadOnlyMemory<float>> vectors;
        try
        {
            await _one.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                vectors = await model.EmbedAsync(request.Texts, role, ct).ConfigureAwait(false);
            }
            finally
            {
                _one.Release();
            }
        }
        finally
        {
            Interlocked.Decrement(ref _calls);
        }

        if (vectors.Count != request.Texts.Count)
            throw new RpcException(new Status(StatusCode.Internal,
                $"the model returned {vectors.Count} vectors for {request.Texts.Count} texts"));
        var reply = new EmbedReply { Model = model.Info.Name };
        foreach (var v in vectors)
        {
            var one = new EmbedVector();
            if (Usable(v.Span, model.Info.Dimensions))
                one.Values.Add(v.ToArray());
            reply.Vectors.Add(one);
        }

        return reply;
    }

    // absent is passage (proto3 zero); an unknown role is refused, or a question would be embedded without its prefix
    internal static EmbedRole RoleOf(EmbedTextRole role)
    {
        return role switch
        {
            EmbedTextRole.Passage => EmbedRole.Passage,
            EmbedTextRole.Query => EmbedRole.Query,
            _ => throw new RpcException(new Status(StatusCode.InvalidArgument,
                $"the text role {(int)role} is not known to this worker"))
        };
    }

    private static bool Usable(ReadOnlySpan<float> vector, int dimensions)
    {
        if (vector.Length != dimensions)
            return false;
        foreach (var x in vector)
            if (!float.IsFinite(x))
                return false;
        return true;
    }
}