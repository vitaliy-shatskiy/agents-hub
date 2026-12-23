using AgentsHub.Memory;
using AgentsHub.Scheduling;
using AgentsHub.Search;
using AgentsHub.Search.Embeddings;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AgentsHub.Core.Embedding;

/// <summary>
///     Runs the <c>embed</c> job every <see cref="EmbeddingConfig.RefreshEvery" />, first one period after start. The
///     writer is never held across a model call. A failed run is logged (an unavailable model once per streak) and never
///     stops the hub.
/// </summary>
internal sealed partial class EmbeddingPump(
    EmbedJob job,
    EmbeddingConfig config,
    TimeProvider time,
    ILogger<EmbeddingPump> log) : BackgroundService
{
    private PeriodicTimer? _timer;
    private bool _unavailable;

    /// <summary>The period counts from the start, not from when the loop first runs on its thread.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _timer = new PeriodicTimer(config.RefreshEvery, time);
        return base.StartAsync(cancellationToken);
    }

    public override void Dispose()
    {
        _timer?.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var timer = _timer ?? throw new InvalidOperationException("the pump runs only after StartAsync");
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await RunOnceAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>One run of the job; throws only when the hub is stopping.</summary>
    internal async Task<JobOutcome?> RunOnceAsync(CancellationToken ct)
    {
        try
        {
            var outcome = await job.RunAsync(null, ct);
            _unavailable = false;
            LogRun(log, outcome.Detail);
            return outcome;
        }
        catch (EmbeddingUnavailableException ex)
        {
            if (!_unavailable)
                LogUnavailable(log, ex.Message);
            _unavailable = true;
            return null;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            LogFailed(log, ex);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "embedding run: {Detail}")]
    static partial void LogRun(ILogger log, string detail);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "facts are not embedded, the model is unavailable: {Reason}; the next run tries again")]
    static partial void LogUnavailable(ILogger log, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "an embedding run failed; the next run tries again")]
    static partial void LogFailed(ILogger log, Exception ex);
}

/// <summary>The vector index over the live tasks' vectors, separate from the facts' <see cref="IVectorIndex" />.</summary>
public sealed class TaskVectors(Int8VectorIndex index) : IDisposable
{
    public IVectorIndex Index => index;

    public void Dispose()
    {
        index.Dispose();
    }
}

internal sealed class NoEcoSignal : IEcoSignal
{
    public bool Paused => false;
}

/// <summary>
///     The core's embedding services, registered only with <c>Embedding:Enabled</c>. Either the scheduler's <c>embed</c>
///     job or the pump runs the refresh, never both.
/// </summary>
public static class EmbeddingRegistrations
{
    /// <param name="background">
    ///     False registers no <see cref="EmbeddingPump" /> (a swap-private start writes nothing of its
    ///     own).
    /// </param>
    public static IServiceCollection AddHubEmbedding(this IServiceCollection services, EmbeddingConfig config,
        bool schedulerRunsEmbed = false,
        bool background = true)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!config.Enabled)
            return services;
        services.AddSingleton(config);
        services.AddSingleton<IEcoSignal>(s =>
        {
            var log = s.GetRequiredService<ILogger<FlagEcoSignal>>();
            if (config.PowerFlagPath is not { } flag)
            {
                EcoLog.NoFlag(log);
                return new NoEcoSignal();
            }

            return new FlagEcoSignal(flag, s.GetRequiredService<TimeProvider>(), message => EcoLog.Flag(log, message));
        });
        services.AddSingleton<IWorkerLauncher>(s =>
            new ProcessWorkerLauncher(config, s.GetRequiredService<ILogger<ProcessWorkerLauncher>>()));
        services.AddSingleton(s => new WorkerActivator(s.GetRequiredService<IWorkerLauncher>(), config,
            s.GetRequiredService<IEcoSignal>(),
            s.GetRequiredService<TimeProvider>(), s.GetRequiredService<ILogger<WorkerActivator>>()));
        services.AddHostedService(s => s.GetRequiredService<WorkerActivator>());
        // the owner's prompts and session starts warm the worker up, except in eco mode
        services.AddSingleton(s =>
            new EmbeddingPrewarm(s.GetRequiredService<WorkerActivator>(), s.GetRequiredService<IEcoSignal>()));
        services.AddSingleton(s => new WorkerEmbeddingModel(s.GetRequiredService<WorkerActivator>(), config));
        // find's model: never fails a find, never waits long, never starts the worker in emergency mode
        services.AddSingleton<IEmbeddingModel>(s => new QueryEmbeddingModel(
            s.GetRequiredService<WorkerEmbeddingModel>(), s.GetRequiredService<IEcoSignal>(),
            config, s.GetRequiredService<ILogger<QueryEmbeddingModel>>()));
        services.AddSingleton<IVectorIndex>(s => new Int8VectorIndex(s.GetRequiredService<IFactEmbeddingStore>(),
            config.ModelKey, config.DataDir,
            s.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IEmbeddingRefresh>(s => new EmbeddingRefresh(s.GetRequiredService<IFactEmbeddingStore>(),
            s.GetRequiredService<WorkerEmbeddingModel>(),
            s.GetRequiredService<IEcoSignal>(), s.GetRequiredService<IVectorIndex>()));
        // task vectors for the duplicate check of an agent's add: same model, own index under <data>\tasks
        services.TryAddSingleton(s =>
            new TaskEmbeddingStore(s.GetRequiredService<HubWriter>(), s.GetRequiredService<HubReader>()));
        services.AddSingleton(s => new TaskVectors(new Int8VectorIndex(
            new TaskVectorStore(s.GetRequiredService<TaskEmbeddingStore>()), config.ModelKey,
            Path.Combine(config.DataDir, "tasks"), s.GetRequiredService<TimeProvider>())));
        services.AddSingleton(s => new EmbedJob(s.GetRequiredService<IEmbeddingRefresh>(),
            s.GetRequiredService<TimeProvider>(), config.BatchSize,
            new EmbeddingRefresh(new TaskVectorStore(s.GetRequiredService<TaskEmbeddingStore>()),
                s.GetRequiredService<WorkerEmbeddingModel>(),
                s.GetRequiredService<IEcoSignal>(), s.GetRequiredService<TaskVectors>().Index)));
        services.AddSingleton<IJobRunner>(s => s.GetRequiredService<EmbedJob>());
        if (config.RefreshEvery > TimeSpan.Zero && !schedulerRunsEmbed && background)
            services.AddHostedService(s => new EmbeddingPump(s.GetRequiredService<EmbedJob>(), config,
                s.GetRequiredService<TimeProvider>(),
                s.GetRequiredService<ILogger<EmbeddingPump>>()));
        return services;
    }
}

internal static partial class EcoLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "{Message}")]
    public static partial void Flag(ILogger log, string message);

    [LoggerMessage(Level = LogLevel.Information,
        Message =
            "no power-mode flag is configured (Embedding:PowerFlagPath): embedding is never paused for emergency mode")]
    public static partial void NoFlag(ILogger log);
}