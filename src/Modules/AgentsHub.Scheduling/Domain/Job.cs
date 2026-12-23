using AgentsHub.Storage;

namespace AgentsHub.Scheduling.Domain;

/// <summary>A scheduled job (<c>sched_Job</c>, D69), run by Quartz.NET from its in-memory store. It names a runner kind compiled into the hub, never a command.</summary>
[LogEntity("job")]
public sealed class Job : ILogged
{
    /// <summary>Unique, lower-kebab.</summary>
    public string Name { get; set; } = "";

    /// <summary>An <c>IJobRunner.Kind</c>: <c>run-checks</c>, <c>index</c>, <c>embed</c>, <c>atlas-refresh</c>.</summary>
    public string Kind { get; set; } = "";

    /// <summary>A Quartz cron expression.</summary>
    public string Cron { get; set; } = "";

    public string? ArgsJson { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTimeOffset? LastRunAt { get; set; }

    /// <summary><c>ok</c>, <c>failed: &lt;reason&gt;</c> or null before the first run.</summary>
    public string? LastOutcome { get; set; }

    public DateTimeOffset? NextFireAt { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
}