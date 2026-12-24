using HotChocolate.Execution.Configuration;

namespace AgentsHub.Core.Graphql;

public static class TaskLiveSchema
{
    public static IRequestExecutorBuilder AddTaskLiveTypes(this IRequestExecutorBuilder b)
    {
        return b.AddTypeExtension<TaskLiveQueries>().AddTypeExtension<ActivityQueries>();
    }
}
