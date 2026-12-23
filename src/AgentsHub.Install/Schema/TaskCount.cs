namespace AgentsHub.Install.Schema;

/// <summary>A build that loses tasks is rolled back. Counts are read from verified copies, never the live database.</summary>
public static class TaskCount
{
    private const string TaskTable = "ubt_Task";

    public static TaskCountCheck Compare(string beforeCopy, string afterCopy)
    {
        var before = SchemaReader.RowCount(beforeCopy, TaskTable);
        var after = SchemaReader.RowCount(afterCopy, TaskTable);
        return new TaskCountCheck(before, after, after < before ? $"the task count fell from {before} to {after}" : null);
    }
}
