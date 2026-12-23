using AgentsHub.Memory.BackFlow;
using AgentsHub.Scheduling;
using AgentsHub.Sessions;
using AgentsHub.Sessions.HookPerf;

namespace AgentsHub.Core;

/// <summary>
///     Starts the scheduler (D69) after the start-up migration and seeds the jobs. A seed is an upsert by name: a
///     restart never duplicates a job, and a disabled job stays disabled. A scheduler that cannot start is logged once and
///     never stops the hub.
/// </summary>
internal sealed partial class SchedulerService(
    HubJobs jobs,
    IReadOnlyList<JobSeed> seeds,
    ILogger<SchedulerService> log) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        SeedReport? report;
        try
        {
            report = await jobs.StartAsync(seeds, cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // the hub serves the owner's backlog without its scheduler: the failure is logged, never thrown at the host
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogNotStarted(log, ex);
            // a start that failed half way leaves nothing running
            await jobs.DisposeAsync().ConfigureAwait(false);
            return;
        }

        LogStarted(log, report!.Upserted, report.KeptDisabled, report.Skipped);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await jobs.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    ///     What the start seeds: <see cref="HubJobs.DefaultSeeds" />, the weekly <see cref="RestoreTestJob.Seed" />, the
    ///     hourly
    ///     <see cref="ClaimReleaseJob.Seed" />, the weekly <see cref="HookPerfJob.Seed" />, then
    ///     <see cref="MemoryRescanJob.Seed" /> when the memory runs.
    /// </summary>
    public static IReadOnlyList<JobSeed> Seeds(HubFeatures features, MemoryConfig memory)
    {
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(memory);
        return features.Memory
            ?
            [
                .. HubJobs.DefaultSeeds, RestoreTestJob.Seed, ClaimReleaseJob.Seed, HookPerfJob.Seed,
                MemoryRescanJob.Seed(memory.RescanMinutes)
            ]
            : [.. HubJobs.DefaultSeeds, RestoreTestJob.Seed, ClaimReleaseJob.Seed, HookPerfJob.Seed];
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message =
            "scheduler started; jobs seeded: {Upserted}; kept disabled: {Disabled}; no runner compiled in: {Skipped}")]
    static partial void LogStarted(ILogger logger, IReadOnlyList<string> upserted, IReadOnlyList<string> disabled,
        IReadOnlyList<string> skipped);

    [LoggerMessage(Level = LogLevel.Error,
        Message =
            "scheduler not started: no job runs and no memory directory can be flipped until the hub is restarted")]
    static partial void LogNotStarted(ILogger logger, Exception exception);
}