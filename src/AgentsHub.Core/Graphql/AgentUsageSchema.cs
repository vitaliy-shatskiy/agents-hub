using HotChocolate.Execution.Configuration;

namespace AgentsHub.Core.Graphql;

public static class AgentUsageSchema
{
    public static IRequestExecutorBuilder AddAgentUsageTypes(this IRequestExecutorBuilder b)
    {
        return b.AddTypeExtension<AgentUsageQueries>();
    }
}
