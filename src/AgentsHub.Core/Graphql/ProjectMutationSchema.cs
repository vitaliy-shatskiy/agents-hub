using HotChocolate.Execution.Configuration;

namespace AgentsHub.Core.Graphql;

public static class ProjectMutationSchema
{
    public static IRequestExecutorBuilder AddProjectMutationTypes(this IRequestExecutorBuilder b)
    {
        return b.AddTypeExtension<ProjectMutations>();
    }
}
