using AgentsHub.Contracts;
using AgentsHub.Search.Embeddings;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace AgentsHub.Worker.Indexer;

/// <summary>
/// The Indexer worker process (D6): the embedding model behind the Embedder service on one named pipe.
/// It owns no data and opens no file but the model directory.
/// </summary>
internal static class Program
{
    // "embedding unavailable", reason on stderr: the core reads both and does not restart at once
    public const int ExitUnavailable = 3;

    public static async Task<int> Main(string[] args)
    {
        try
        {
            var options = WorkerOptions.From(new ConfigurationBuilder().AddCommandLine(args).Build());
            using var model = OnnxEmbeddingModel.Load(options);
            await using var app = Build(options, model);
            using var input = StdIo.OpenInput();
            if (options.WatchParent)
                ParentWatch.StopWhenClosed(input, app.Lifetime, StdIo.Error);
            await app.RunAsync();
            return 0;
        }
        catch (EmbeddingUnavailableException ex)
        {
            await StdIo.Error.WriteLineAsync($"embedding unavailable: {ex.Message}");
            return ExitUnavailable;
        }
    }

    /// <summary>
    /// gRPC on the named pipe only: an empty builder reads no address from the environment or a settings file,
    /// and the pipe admits the worker's own account only.
    /// </summary>
    public static WebApplication Build(WorkerOptions options, IEmbeddingModel model)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("the worker listens on a Windows named pipe");
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore();
        builder.WebHost.UseNamedPipes(o => o.CurrentUserOnly = true);
        builder.WebHost.ConfigureKestrel(k =>
            k.ListenNamedPipe(options.PipeName, l => l.Protocols = HttpProtocols.Http2));
        builder.Services.AddGrpc(o =>
        {
            // a character is at most 4 bytes on the wire; the service itself refuses oversize calls with a reason
            o.MaxReceiveMessageSize = options.MaxBatchChars * 4 + (1 << 20);
            o.MaxSendMessageSize = null;
        });
        builder.Services.AddSingleton(_ => new EmbedderService(model, options));
        var app = builder.Build();
        app.MapGrpcService<EmbedderService>();
        return app;
    }
}

/// <summary>
/// Ties the worker to its core: the core holds the other end of stdin and never writes, so stdin ends when the
/// core closes it or exits in any way, a crash included, and the worker stops.
/// </summary>
internal static class ParentWatch
{
    public static async Task<string> WhenClosedAsync(Stream input, CancellationToken ct)
    {
        var buffer = new byte[64];
        try
        {
            while (await input.ReadAsync(buffer, ct) > 0)
            {
            }

            return "the core closed the worker's input";
        }
        catch (IOException ex)
        {
            return $"the worker's input broke ({ex.Message})";
        }
    }

    public static void StopWhenClosed(Stream input, IHostApplicationLifetime lifetime, TextWriter log)
    {
        _ = Task.Run(async () =>
        {
            string why;
            try
            {
                why = await WhenClosedAsync(input, lifetime.ApplicationStopping);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            await log.WriteLineAsync($"stopping: {why}");
            lifetime.StopApplication();
        });
    }
}