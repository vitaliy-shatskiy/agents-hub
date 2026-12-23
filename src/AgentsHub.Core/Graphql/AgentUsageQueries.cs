using HotChocolate;
using HotChocolate.Types;

namespace AgentsHub.Core.Graphql;

/// <summary>The agent usage read: thin over <see cref="AgentUsageExporter" />; no table, no ingest.</summary>
[ExtendObjectType(OperationTypeNames.Query)]
public sealed class AgentUsageQueries
{
    /// <summary>False on a hub with no usage snapshot configured: the site leaves the Agents place out.</summary>
    public bool GetAgentUsageEnabled([Service] AgentUsageExporter usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        return usage.Options.Snapshot is not null;
    }

    /// <summary>The agent usage snapshot with its runs in [from, to) (unset: the last 7 days) and its state.</summary>
    public Task<AgentUsage> GetAgentUsageAsync([Service] AgentUsageExporter usage, CancellationToken ct,
        DateTimeOffset? from = null, DateTimeOffset? to = null)
    {
        ArgumentNullException.ThrowIfNull(usage);
        return usage.ReadAsync(from, to, ct);
    }
}
