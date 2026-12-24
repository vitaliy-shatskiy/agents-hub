using HotChocolate;
using HotChocolate.Execution.Configuration;

namespace AgentsHub.Core.Graphql;

public static class GraphSchema
{
    public static IRequestExecutorBuilder AddGraphTypes(this IRequestExecutorBuilder b)
    {
        return b.AddTypeExtension<GraphQueries>().AddTypeExtension<GraphStartQueries>()
            .AddTypeExtension<GraphActivityQueries>().AddType<SiteGraphNode>();
    }
}
