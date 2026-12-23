using HotChocolate.Execution.Configuration;

namespace AgentsHub.Core.Graphql;

public static class TaskCardSchema
{
    public static IRequestExecutorBuilder AddTaskCardTypes(this IRequestExecutorBuilder b)
    {
        return b.AddTypeExtension<TaskCardFields>();
    }
}
