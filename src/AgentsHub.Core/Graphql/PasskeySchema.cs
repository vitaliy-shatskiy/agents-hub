using HotChocolate;
using HotChocolate.Execution.Configuration;

namespace AgentsHub.Core.Graphql;

public static class PasskeySchema
{
    public static IRequestExecutorBuilder AddPasskeyTypes(this IRequestExecutorBuilder b)
    {
        return b.AddType<PasskeyNode>().AddTypeExtension<PasskeyQueries>().AddTypeExtension<PasskeyMutations>();
    }
}
