using HotChocolate.Execution.Configuration;

namespace AgentsHub.Core.Graphql;

public static class AtlasSchema
{
    public static IRequestExecutorBuilder AddAtlasTypes(this IRequestExecutorBuilder b)
    {
        return b.AddTypeExtension<AtlasQueries>().AddTypeExtension<AtlasCheckQueries>();
    }
}
