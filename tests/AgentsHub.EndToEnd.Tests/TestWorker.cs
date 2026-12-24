using AgentsHub.Search.Embeddings;
using AgentsHub.Worker.Indexer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using WorkerProgram = AgentsHub.Worker.Indexer.Program;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The worker's host in this process on its own pipe, over a test model.</summary>
public sealed class TestWorker : IAsyncDisposable, IDisposable
{
    private readonly WebApplication _app;

    private TestWorker(WebApplication app, string pipe)
    {
        _app = app;
        Pipe = pipe;
    }

    public string Pipe { get; }

    public IReadOnlyCollection<string> Addresses =>
    [
        .. _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses
    ];

    public void Dispose()
    {
        Stop();
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(CancellationToken.None);
        await _app.DisposeAsync();
    }

    public static async Task<TestWorker> StartAsync(IEmbeddingModel model, int batchSize = 32,
        int maxBatchChars = 400_000, string? pipe = null)
    {
        var worker = Create(model, batchSize, maxBatchChars, pipe);
        await worker._app.StartAsync(TestContext.Current.CancellationToken);
        return worker;
    }

    /// <summary>Starts the host before it returns, for a launcher whose <c>Start</c> is not async.</summary>
    public static TestWorker Start(IEmbeddingModel model, int batchSize = 32, int maxBatchChars = 400_000,
        string? pipe = null)
    {
        var worker = Create(model, batchSize, maxBatchChars, pipe);
        worker._app.Start();
        return worker;
    }

    /// <summary>For a process whose <c>Kill</c> and <c>Dispose</c> are not async.</summary>
    public void Stop()
    {
        ((IDisposable)_app).Dispose(); // the host's own blocking dispose: the server closes the pipe
    }

    private static TestWorker Create(IEmbeddingModel model, int batchSize, int maxBatchChars, string? pipe)
    {
        pipe ??= $"agents-hub-test-indexer-{Guid.NewGuid():N}";
        var app = WorkerProgram.Build(new WorkerOptions(pipe, null, BatchSize: batchSize, MaxBatchChars: maxBatchChars),
            model);
        return new TestWorker(app, pipe);
    }
}
