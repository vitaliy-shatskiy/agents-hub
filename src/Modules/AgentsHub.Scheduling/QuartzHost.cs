using AgentsHub.Storage;
using Quartz;
using Quartz.Extensibility;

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

    public bool IsRunning => _scheduler.Status is SchedulerStatus.Running;

    public async ValueTask DisposeAsync()
    {
        await _scheduler.Shutdown(true).ConfigureAwait(false);
    }

    public static async Task<QuartzHost> StartAsync(HubJobs jobs, TimeProvider time, CancellationToken ct)
    {
        var scheduler = await QuartzSchedulerBuilder.Create(q => q
            .ConfigureScheduler(o =>
            {
                o.InstanceName = "agents-hub-" + Guid.NewGuid().ToString("N");
                o.InstanceId = "hub";
                // a stop cancels a running job's token, so a long run cannot hold the service stop
                o.ShutdownJobInterruption = ShutdownJobInterruption.WhenWaitingForJobs;
            })
            .UseInMemoryStore()
            .UseDefaultThreadPool(2)
            .UseJobFactory(new Factory(jobs))).BuildScheduler(ct).ConfigureAwait(false);
        await scheduler.Start(ct).ConfigureAwait(false);
        return new QuartzHost(scheduler, time);
    }

    public async Task ScheduleAsync(JobView job, TimeSpan? catchUpAfter, CancellationToken ct)
    {
        var detail = JobBuilder.Create<HubQuartzJob>().WithIdentity(job.Name).UsingJobData("name", job.Name)
            .StoreDurably().Build();
        var cron = TriggerBuilder.Create().WithIdentity(job.Name).ForJob(detail)
            .WithCronSchedule(job.Cron,
                x => x.InTimeZone(TimeZoneInfo.Local).WithMisfireInstruction(CronTriggerMisfireInstruction.FireAndProceed)).Build();
        await _scheduler.ScheduleJob(detail, [cron], new ScheduleJobOptions { Replace = true }, ct).ConfigureAwait(false);
        if (catchUpAfter is { } delay)
        {
            var once = TriggerBuilder.Create().WithIdentity(job.Name, CatchUp).ForJob(detail)
                .StartAt(_time.GetUtcNow() + delay)
                .WithSimpleSchedule(x => x.WithRepeatCount(0).WithMisfireInstruction(SimpleTriggerMisfireInstruction.FireNow)).Build();
            await _scheduler.ScheduleJob(once, cancellationToken: ct).ConfigureAwait(false);
        }
    }

    /// <summary>Null for a one-time trigger that has fired.</summary>
    public async Task<IReadOnlyList<DateTimeOffset?>> NextFireTimesAsync(CancellationToken ct)
    {
        var times = new List<DateTimeOffset?>();
        foreach (var key in await _scheduler.GetTriggerKeys(GroupMatcher<TriggerKey>.AnyGroup(), ct)
                     .ConfigureAwait(false))
            if (await _scheduler.GetTrigger(key, ct).ConfigureAwait(false) is { } trigger)
                times.Add(trigger.NextFireTimeUtc);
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
        public ValueTask<JobScope> CreateJob(TriggerFiredBundle bundle, IScheduler scheduler,
            CancellationToken cancellationToken = default)
        {
            return ValueTask.FromResult(new JobScope(new HubQuartzJob(jobs)));
        }

        public ValueTask ReturnJob(JobScope scope, CancellationToken cancellationToken = default)
        {
            return ValueTask.CompletedTask;
        }
    }

    [DisallowConcurrentExecution]
    private sealed class HubQuartzJob(HubJobs jobs) : IJob
    {
        public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
        {
            var name = context.MergedJobDataMap.GetString("name")!;
            try
            {
                await jobs.RunAndRecordAsync(name, ChangeContext.Hub, true, cancellationToken)
                    .ConfigureAwait(false);
            }
#pragma warning disable CA1031 // a job's record that cannot be written must not kill the scheduler thread
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                throw new JobExecutionException(ex);
            }
        }
    }
}