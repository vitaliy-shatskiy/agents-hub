using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     How the snapshot was found: <c>ok</c>, <c>missing</c> (no file yet), <c>unreadable</c> (does not parse),
///     <c>stale</c> (older than an hour).
/// </summary>
public enum AgentUsageState
{
    Ok,
    Missing,
    Unreadable,
    Stale
}

/// <summary>
///     The agent usage snapshot for a period: runs in [from, to), quotas, credits, down-now and sources; <c>ageSeconds</c>
///     since <c>generated</c> (null without a snapshot), <c>error</c> why it is unreadable.
/// </summary>
public sealed record AgentUsage(
    AgentUsageState State,
    DateTimeOffset? Generated,
    long? AgeSeconds,
    string? Error,
    IReadOnlyList<AgentUsageSource> Sources,
    IReadOnlyList<AgentUsageRun> Runs,
    IReadOnlyList<AgentUsageQuota> Quotas,
    IReadOnlyList<AgentUsageCredit> Credits,
    IReadOnlyList<AgentUsageDown> Down);

/// <summary>
///     A source the exporter read: <c>ok</c> false with its error when it was missing or unreadable, <c>skipped</c>
///     malformed lines.
/// </summary>
public sealed record AgentUsageSource(string Name, bool Ok, int Rows, int? Skipped = null, string? Error = null);

/// <summary>
///     One agent run: <c>class</c> claude, local, 3p or credit; <c>status</c> ok, failed, timeout, no_answer or
///     error.
/// </summary>
/// <remarks>
///     <c>ts</c>, <c>model</c> and <c>seconds</c> are null when the exporter's source did not say (a row without a time, a
///     subagent
///     that never resolved a model, a row without a wall time); a run without one of those keys is not the snapshot's
///     shape. A run without a
///     time is in every period, after the timed ones.
/// </remarks>
public sealed record AgentUsageRun(
    DateTimeOffset? Ts,
    string Class,
    string? Model,
    string Status,
    double CostUsd,
    bool CostEstimated,
    double? Seconds,
    string? Effort = null,
    string? Harness = null,
    AgentUsageTokens? Tokens = null,
    string? Project = null);

public sealed record AgentUsageTokens(long In, long Out, long CacheRead, long CacheWrite);

/// <summary>A free pool's use today; <c>spent</c> null when the quota script could not tell.</summary>
public sealed record AgentUsageQuota(
    string Pool,
    double? UsedToday = null,
    double? LimitToday = null,
    bool? Spent = null);

/// <summary>
///     A credit account's grant against its ledger spend: <c>leftUsdEstimate</c> is grants minus spend (no platform read),
///     the pace is
///     what is left per day to the nearest expiry.
/// </summary>
public sealed record AgentUsageCredit(
    string Account,
    double GrantUsd,
    double SpentUsd,
    double LeftUsdEstimate,
    DateTimeOffset? Granted = null,
    DateTimeOffset? Expires = null,
    double? PaceUsdPerDayNeeded = null);

/// <summary>An agent class the router reports down now.</summary>
public sealed record AgentUsageDown(string Class, string Reason, DateTimeOffset? LastSeen = null);

/// <summary>
///     What a refresh ended with: the snapshot for the period after it, and the exporter's failure (its exit code and last
///     stderr line,
///     or the cap) when it wrote none - the snapshot is then the previous one.
/// </summary>
[GraphQLName("AgentUsageRefresh")]
public sealed record AgentUsageRefresh(AgentUsage Usage, string? Error);