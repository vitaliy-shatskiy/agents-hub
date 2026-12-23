using HotChocolate;
using HotChocolate.Execution.Configuration;

namespace AgentsHub.Core.Graphql;

public static class MemorySchema
{
    public static IRequestExecutorBuilder AddMemoryTypes(this IRequestExecutorBuilder b)
    {
        ArgumentNullException.ThrowIfNull(b);
        return b.AddType<FactNode>().AddType<MemoryCardNode>().AddType<FactConflictNode>()
            .AddTypeExtension<MemoryQueries>().AddTypeExtension<FactActivityQueries>()
            .AddDataLoader<FactRowLoader>().AddDataLoader<FactCardsLoader>().AddDataLoader<CardByIdLoader>()
            .AddDataLoader<FactConflictLoader>()
            .AddDataLoader<SupersededByLoader>();
    }
}
