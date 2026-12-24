using HotChocolate.Execution.Configuration;

namespace AgentsHub.Core.Graphql;

public static class FactMutationSchema
{
    public static IRequestExecutorBuilder AddFactMutationTypes(this IRequestExecutorBuilder b)
    {
        ArgumentNullException.ThrowIfNull(b);
        return b.AddTypeExtension<FactMutations>().AddTypeExtension<FactConflictChoices>();
    }
}
