using AgentsHub.Scheduling;
using AgentsHub.Storage;

namespace AgentsHub.Memory.BackFlow;

/// <summary>The <c>memory-rescan</c> job (D32): rescans every configured root, catching edits that no hook ping or watcher event announced.</summary>
public sealed class MemoryRescanJob(IBackFlow backFlow) : IJobRunner
{
    public const string JobKind = "memory-rescan";

    public string Kind => JobKind;

    public async Task<JobOutcome> RunAsync(string? argsJson, CancellationToken ct)
    {
        var changed = await backFlow.RescanAsync(ChangeContext.Hub, ct).ConfigureAwait(false);
        return new JobOutcome(true,
            $"{changed.Count} memory files taken in, {changed.Sum(c => c.Conflicts.Count)} conflicts recorded");
    }

    /// <summary>The job's definition: every <paramref name="minutes" /> minutes (1-59), on the minute.</summary>
    public static JobSeed Seed(int minutes)
    {
        return minutes is >= 1 and <= 59
            ? new JobSeed(JobKind, JobKind, $"0 0/{minutes} * * * ?")
            : throw new ArgumentOutOfRangeException(nameof(minutes));
    }
}
