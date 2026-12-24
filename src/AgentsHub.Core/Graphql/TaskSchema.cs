using HotChocolate;
using HotChocolate.Execution.Configuration;

namespace AgentsHub.Core.Graphql;

public static class TaskSchema
{
    public static IRequestExecutorBuilder AddTaskListTypes(this IRequestExecutorBuilder b)
    {
        ArgumentNullException.ThrowIfNull(b);
        return b.AddType<TaskNode>().AddTypeExtension<TaskListQueries>()
            .AddDataLoader<TaskByIdLoader>().AddDataLoader<TaskStatsLoader>().AddDataLoader<BlockedReasonLoader>()
            .AddDataLoader<ProjectCreationLoader>();
    }
}
