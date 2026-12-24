using AgentsHub.Graph;
using AgentsHub.Memory;
using AgentsHub.Search;
using AgentsHub.Search.Embeddings;
using AgentsHub.Ubt;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The brief's vector is waited for until the caller's deadline less the reserve, then full text.</summary>
public sealed class MemoryCorePackDeadlineTests : MemoryCoreTestBase
{
    [Fact]
    public async Task Pack_CallerDeadline_StalledEmbedder_FullTextPackBeforeTheDeadline()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var model = new StalledQueryModel();
        // only find runs on the fake clock (the deadline's wait is find's); the rest of the hub keeps the system clock
        var s = await StartAsync(configure: services => services.AddSingleton(sp =>
            new HybridSearchService(sp.GetRequiredService<IUbtService>(),
                sp.GetRequiredService<IMemoryService>(), sp.GetRequiredService<IGraphService>(), new RankFusion(),
                clock, new OneVectorIndex(), model)));
        var fact = await Memory(s)
            .FactAdd(
                new FactAddRequest { Envelope = Owner, Type = "project", Text = "The kettle is descaled monthly." },
                Call());
        var deadline = clock.GetUtcNow().UtcDateTime + TimeSpan.FromSeconds(1);

        var pack = Memory(s).Pack(new PackRequest { Envelope = Owner, Brief = "kettle", BudgetChars = 1500 },
            new DeadlineCall(deadline, Ct));
        await model.Asked.Task.WaitAsync(TestTimeouts.Hang, Ct);
        // the deadline less the 300 ms reserve: the vector is given up here, 300 ms of the caller's time still left
        clock.Advance(TimeSpan.FromMilliseconds(700));
        // a guard against a hang only: the wait ends on the fake clock
        var reply = await pack.WaitAsync(TestTimeouts.Hang, Ct);

        Assert.True(clock.GetUtcNow().UtcDateTime < deadline);
        Assert.False(reply.VectorsUsed);
        Assert.Contains(fact.Fact.DisplayId, reply.Text, StringComparison.Ordinal);
    }

    /// <summary>A query is never answered: the call ends only when its token does.</summary>
    private sealed class StalledQueryModel : IEmbeddingModel
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public EmbeddingModelInfo Info { get; } = new("stalled-model-1", 4, 512);

        public async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
            CancellationToken ct)
        {
            Asked.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("unreachable");
        }
    }

    /// <summary>An index that holds a vector (so find asks the model) and finds nothing.</summary>
    private sealed class OneVectorIndex : IVectorIndex
    {
        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k, CancellationToken ct)
        {
            return Task.FromResult<IReadOnlyList<VectorHit>>([]);
        }

        public Task<IReadOnlyList<VectorHit>> SearchAsync(ReadOnlyMemory<float> query, int k,
            IReadOnlyCollection<long>? orgIds, CancellationToken ct)
        {
            return Task.FromResult<IReadOnlyList<VectorHit>>([]);
        }

        public Task<int> CountAsync(CancellationToken ct)
        {
            return Task.FromResult(1);
        }

        public void Invalidate()
        {
        }
    }

    /// <summary>A call context whose caller set a deadline.</summary>
    private sealed class DeadlineCall(DateTime deadline, CancellationToken ct) : ServerCallContext
    {
        protected override string MethodCore => "Pack";
        protected override string HostCore => "test";
        protected override string PeerCore => "test";
        protected override DateTime DeadlineCore => deadline;
        protected override Metadata RequestHeadersCore { get; } = [];
        protected override CancellationToken CancellationTokenCore => ct;
        protected override Metadata ResponseTrailersCore { get; } = [];
        protected override Status StatusCore { get; set; }
        protected override WriteOptions? WriteOptionsCore { get; set; }
        protected override AuthContext AuthContextCore { get; } = new(null, []);

        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options)
        {
            throw new NotSupportedException("the test's call makes no outgoing calls");
        }

        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders)
        {
            return Task.CompletedTask;
        }
    }
}
