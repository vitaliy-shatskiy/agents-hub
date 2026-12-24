using AgentsHub.Scheduling;

namespace AgentsHub.Search.Embeddings;

/// <summary>
/// The <c>embed</c> job: embeds batches until nothing is pending, the eco signal pauses (asked before every batch) or two minutes pass.
/// One run at a time: a second one does nothing and says so. With <paramref name="tasks"/>, the live tasks' vectors follow in the same budget.
/// </summary>
public sealed class EmbedJob(
    IEmbeddingRefresh refresh,
    TimeProvider time,
    int batch = EmbedJob.DefaultBatch,
    IEmbeddingRefresh? tasks = null) : IJobRunner
{
    public const int DefaultBatch = 32;
    private const int NamedSkips = 5;
    private static readonly TimeSpan Budget = TimeSpan.FromMinutes(2);

    private int _running;

    public string Kind => "embed";

    public async Task<JobOutcome> RunAsync(string? argsJson, CancellationToken ct)
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            return new JobOutcome(true, "already running");
        try
        {
            return await RunAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    private async Task<JobOutcome> RunAsync(CancellationToken ct)
    {
        var until = time.GetUtcNow() + Budget;
        var total = 0;
        var skipped = new List<SkippedFact>();
        EmbedBatch done;
        do
        {
            done = await refresh.RunBatchAsync(batch, ct).ConfigureAwait(false);
            total += done.Embedded;
            skipped.AddRange(done.Skipped);
        } while (done.Embedded + done.Skipped.Count == batch && time.GetUtcNow() < until);

        if (done.Paused && total == 0 && skipped.Count == 0)
            return new JobOutcome(true,
                $"paused (emergency or unreadable flag), {await refresh.PendingAsync(ct).ConfigureAwait(false)} pending");
        var detail = $"{total} facts embedded";
        if (skipped.Count > 0)
            detail +=
                $", {skipped.Count} skipped ({string.Join("; ", skipped.Take(NamedSkips).Select(s => $"F-{s.FactId}: {s.Reason}"))}"
                + (skipped.Count > NamedSkips ? "; ..." : "") + ")";
        if (done.Paused)
            return new JobOutcome(true, detail + ", then paused (emergency or unreadable flag)");
        if (tasks is not null)
            detail += await TasksAsync(tasks, until, ct).ConfigureAwait(false);
        return new JobOutcome(true, detail);
    }

    /// <summary>The task batches after the facts; returns the detail to append to the run's outcome.</summary>
    private async Task<string> TasksAsync(IEmbeddingRefresh refresh, DateTimeOffset until, CancellationToken ct)
    {
        var total = 0;
        var skipped = new List<SkippedFact>();
        EmbedBatch done;
        do
        {
            done = await refresh.RunBatchAsync(batch, ct).ConfigureAwait(false);
            total += done.Embedded;
            skipped.AddRange(done.Skipped);
        } while (done.Embedded + done.Skipped.Count == batch && time.GetUtcNow() < until);

        if (total == 0 && skipped.Count == 0 && !done.Paused)
            return ""; // nothing pending: the facts' detail stays as it was
        var detail = $", {total} tasks embedded";
        if (skipped.Count > 0)
            detail +=
                $", {skipped.Count} skipped ({string.Join("; ", skipped.Take(NamedSkips).Select(s => $"#{s.FactId}: {s.Reason}"))}"
                + (skipped.Count > NamedSkips ? "; ..." : "") + ")";
        return done.Paused ? detail + ", then paused (emergency or unreadable flag)" : detail;
    }
}