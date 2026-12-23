using AgentsHub.Scheduling;
using AgentsHub.Storage;

namespace AgentsHub.Sessions;

/// <summary>
///     Releases the claims of idle sessions whose end never reached the hub (a killed terminal, the hub down).
/// </summary>
public sealed class ClaimReleaseJob(ISessionService sessions) : IJobRunner
{
    public const string JobKind = "claim-release";

    /// <summary>Hourly, at minute 15, clear of the other jobs' minutes.</summary>
    public static JobSeed Seed { get; } = new(JobKind, JobKind, "0 15 * * * ?");

    public string Kind => JobKind;

    public async Task<JobOutcome> RunAsync(string? argsJson, CancellationToken ct)
    {
        var released = await sessions.ReleaseIdleClaimsAsync(ChangeContext.Hub, ct).ConfigureAwait(false);
        return new JobOutcome(true, $"{released.Count} claims released");
    }
}