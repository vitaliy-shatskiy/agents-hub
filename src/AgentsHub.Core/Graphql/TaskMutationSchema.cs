using HotChocolate.Execution.Configuration;

namespace AgentsHub.Core.Graphql;

public static class TaskMutationSchema
{
    public static IRequestExecutorBuilder AddTaskMutationTypes(this IRequestExecutorBuilder b)
    {
        return b.AddTypeExtension<TaskMutations>().AddTypeExtension<TaskLimitQueries>();
    }
}
