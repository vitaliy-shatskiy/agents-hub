using HotChocolate.Execution.Configuration;

namespace AgentsHub.Core.Graphql;

public static class UndoSchema
{
    public static IRequestExecutorBuilder AddUndoTypes(this IRequestExecutorBuilder b)
    {
        return b.AddTypeExtension<UndoQueries>().AddTypeExtension<UndoMutations>();
    }
}
