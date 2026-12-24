using AgentsHub.Scheduling;

namespace AgentsHub.Memory.BackFlow;

/// <summary>The scheduled rescan counts only when it really runs: the job enabled and successful within twice its period.</summary>
/// <param name="jobs">Null when <c>Scheduling:Enabled</c> is off.</param>
public sealed class ScheduledRescan(IHubJobs? jobs, TimeSpan every, TimeProvider time) : IRescanSchedule
{
    public async Task<string?> MissingAsync(CancellationToken ct)
    {
        if (jobs is null)
            return
                "the hub's scheduler is off, so no periodic memory rescan catches up the edits a hook ping missed: set Scheduling:Enabled "
                + "to true in the machine config (the service's environment entry Scheduling__Enabled=true) and restart the hub "
                + "(elevated: aghub install restart)";
        if (!jobs.IsRunning)
            return
                "the hub's scheduler is not running (Scheduling:Enabled is on, but it did not start or was stopped; the hub's log says why), "
                + "so no periodic memory rescan runs: restart the hub (elevated: aghub install restart)";
        var job = (await jobs.ListAsync(ct).ConfigureAwait(false)).FirstOrDefault(j =>
            string.Equals(j.Kind, MemoryRescanJob.JobKind, StringComparison.Ordinal) && j.Enabled);
        var window = every * 2;
        if (job is null)
            return
                $"no enabled job of kind {MemoryRescanJob.JobKind} is registered with the hub's scheduler: the hub seeds one at start "
                + $"(every Memory:RescanMinutes, now {every.TotalMinutes:0}) unless it was disabled, and a disabled one stays disabled: enable it "
                + "(sched_Job.Enabled) and restart the hub";
        if (job.LastRunAt is not { } last || !string.Equals(job.LastOutcome, "ok", StringComparison.Ordinal) ||
            time.GetUtcNow() - last > window)
            return
                $"the job {job.Name} has not run successfully within {window.TotalMinutes:0} minutes (last: {job.LastOutcome ?? "never"}): "
                + $"the running scheduler runs it every {every.TotalMinutes:0} minutes; flip after its next successful run";
        return null;
    }
}
