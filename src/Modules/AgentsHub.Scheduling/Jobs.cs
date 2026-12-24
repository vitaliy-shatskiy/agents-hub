using AgentsHub.Storage;

namespace AgentsHub.Scheduling;

public sealed record JobOutcome(bool Ok, string Detail);

/// <summary>Runs jobs of one <see cref="Kind"/>. Registered at start; a job of an unknown kind is refused.</summary>
public interface IJobRunner
{
    string Kind { get; }

    Task<JobOutcome> RunAsync(string? argsJson, CancellationToken ct);
}

public sealed record JobView(
    string Name,
    string Kind,
    string Cron,
    bool Enabled,
    DateTimeOffset? LastRunAt,
    string? LastOutcome,
    DateTimeOffset? NextFireAt);

/// <summary>Definitions live in <c>sched_Job</c>; a missed periodic job fires once at start, staggered (D69).</summary>
public interface IHubJobs
{
    /// <summary>False when stopped: a definition or a manual run then runs nothing periodically.</summary>
    bool IsRunning { get; }

    /// <exception cref="RefusedException">An unknown kind, a bad cron expression or a name in use by another kind.</exception>
    Task<JobView> UpsertAsync(string name, string kind, string cron, string? argsJson, ChangeContext ctx,
        CancellationToken ct);

    Task<IReadOnlyList<JobView>> ListAsync(CancellationToken ct);

    /// <summary>Runs the job now, outside its schedule, and records the outcome.</summary>
    Task<JobOutcome> RunNowAsync(string name, ChangeContext ctx, CancellationToken ct);
}