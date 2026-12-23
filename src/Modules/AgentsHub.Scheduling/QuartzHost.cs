using System.Collections.Specialized;
using AgentsHub.Storage;
using Quartz;
using Quartz.Impl;
using Quartz.Impl.Matchers;
using Quartz.Spi;

namespace AgentsHub.Scheduling;

/// <summary>
/// In-memory Quartz.NET (D69). A trigger that misfires while the hub runs fires once; two runs of one job never overlap.
/// No plugin, exporter or remoting is configured: nothing listens.
/// </summary>
internal sealed class QuartzHost : IAsyncDisposable
{
    private const string CatchUp = "catch-up";

    private readonly IScheduler _scheduler;

    private readonly TimeProvider _time;

    private QuartzHost(IScheduler scheduler, TimeProvider time)
    {
        _scheduler = scheduler;
        _time = time;
    }

    public bool IsRunning => _scheduler.IsStarted && !_scheduler.InStandbyMode && !_scheduler.IsShutdown;

    public async ValueTask DisposeAsync()
    {
        await _scheduler.Shutdown(true).ConfigureAwait(false);
    }

    public static async Task<QuartzHost> StartAsync(HubJobs jobs, TimeProvider time, CancellationToken ct)
    {
        var properties = new NameValueCollection
        {
            ["quartz.scheduler.instanceName"] = "agents-hub-" + Guid.NewGuid().ToString("N"),
            ["quartz.jobStore.type"] = "Quartz.Simpl.RAMJobStore, Quartz",
            ["quartz.scheduler.instanceId"] = "hub",
            ["quartz.threadPool.maxConcurrency"] = "2",
            // a stop cancels a running job's token, so a long run cannot hold the service stop
            ["quartz.scheduler.interruptJobsOnShutdownWithWait"] = "true"
        };
        var scheduler = await new StdSchedulerFactory(properties).GetScheduler(ct).ConfigureAwait(false);
        scheduler.JobFactory = new Factory(jobs);
        await scheduler.Start(ct).ConfigureAwait(false);
        return new QuartzHost(scheduler, time);
    }

    public async Task ScheduleAsync(JobView job, TimeSpan? catchUpAfter, CancellationToken ct)
    {
        var detail = JobBuilder.Create<HubQuartzJob>().WithIdentity(job.Name).UsingJobData("name", job.Name)
            .StoreDurably().Build();
        var cron = TriggerBuilder.Create().WithIdentity(job.Name).ForJob(detail)
            .WithCronSchedule(job.Cron,
                x => x.InTimeZone(TimeZoneInfo.Local).WithMisfireHandlingInstructionFireAndProceed()).Build();
        await _scheduler.ScheduleJob(detail, new HashSet<ITrigger> { cron }, true, ct).ConfigureAwait(false);
        if (catchUpAfter is { } delay)
        {
            var once = TriggerBuilder.Create().WithIdentity(job.Name, CatchUp).ForJob(detail)
                .StartAt(_time.GetUtcNow() + delay)
                .WithSimpleSchedule(x => x.WithRepeatCount(0).WithMisfireHandlingInstructionFireNow()).Build();
            await _scheduler.ScheduleJob(once, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Null for a one-time trigger that has fired.</summary>
    public async Task<IReadOnlyList<DateTimeOffset?>> NextFireTimesAsync(CancellationToken ct)
    {
        var times = new List<DateTimeOffset?>();
        foreach (var key in await _scheduler.GetTriggerKeys(GroupMatcher<TriggerKey>.AnyGroup(), ct)
                     .ConfigureAwait(false))
            if (await _scheduler.GetTrigger(key, ct).ConfigureAwait(false) is { } trigger)
                times.Add(trigger.GetNextFireTimeUtc());
        return times;
    }

    public async Task RescheduleAsync(JobView job, CancellationToken ct)
    {
        await _scheduler.DeleteJob(new JobKey(job.Name), ct).ConfigureAwait(false);
        if (job.Enabled)
            await ScheduleAsync(job, null, ct).ConfigureAwait(false);
    }

    private sealed class Factory(HubJobs jobs) : IJobFactory
    {
        public IJob NewJob(TriggerFiredBundle bundle, IScheduler scheduler)
        {
            return new HubQuartzJob(jobs);
        }

        public void ReturnJob(IJob job)
        {
        }
    }

    [DisallowConcurrentExecution]
    private sealed class HubQuartzJob(HubJobs jobs) : IJob
    {
        public async Task Execute(IJobExecutionContext context)
        {
            var name = context.MergedJobDataMap.GetString("name")!;
            try
            {
                await jobs.RunAndRecordAsync(name, ChangeContext.Hub, true, context.CancellationToken)
                    .ConfigureAwait(false);
            }
#pragma warning disable CA1031 // a job's record that cannot be written must not kill the scheduler thread
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                throw new JobExecutionException(ex, false);
            }
        }
    }
}