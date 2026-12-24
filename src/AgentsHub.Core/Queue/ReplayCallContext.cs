using Grpc.Core;

namespace AgentsHub.Core.Queue;

/// <summary>
///     The call context a replayed line runs its rpc handler with: only the cancellation token carries meaning, and
///     <see cref="FromQueue" /> for a handler that must tell a line applied later from a live call.
/// </summary>
internal sealed class ReplayCallContext(string method, CancellationToken ct) : ServerCallContext
{
    /// <summary>True when <see cref="QueueReplayer" /> applies a queued line with this context.</summary>
    public bool FromQueue { get; init; }

    protected override string MethodCore => method;
    protected override string HostCore => "queue";
    protected override string PeerCore => "queue";
    protected override DateTime DeadlineCore => DateTime.MaxValue;
    protected override Metadata RequestHeadersCore { get; } = [];
    protected override CancellationToken CancellationTokenCore => ct;
    protected override Metadata ResponseTrailersCore { get; } = [];

    protected override Status StatusCore { get; set; }

    protected override WriteOptions? WriteOptionsCore { get; set; }

    protected override AuthContext AuthContextCore { get; } = new(null, []);

    protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options)
    {
        throw new NotSupportedException("a replayed line makes no outgoing calls");
    }

    protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders)
    {
        return Task.CompletedTask;
    }
}