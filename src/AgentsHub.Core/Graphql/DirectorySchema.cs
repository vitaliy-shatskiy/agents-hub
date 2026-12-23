using HotChocolate;
using HotChocolate.Execution.Configuration;

namespace AgentsHub.Core.Graphql;

public static class DirectorySchema
{
    public static IRequestExecutorBuilder AddDirectoryTypes(this IRequestExecutorBuilder b)
    {
        ArgumentNullException.ThrowIfNull(b);
        b.Services.AddSingleton<DirectoryComparisons>();
        b.Services.AddSingleton<SwitchProgress>();
        return b.AddType<MemoryDirectoryNode>().AddTypeExtension<DirectoryQueries>()
            .AddTypeExtension<DirectoryMutations>()
            .AddTypeExtension<SwitchSubscription>();
    }
}
