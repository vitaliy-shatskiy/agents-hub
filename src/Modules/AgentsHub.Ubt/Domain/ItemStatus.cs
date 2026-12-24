namespace AgentsHub.Ubt.Domain;

/// <summary>A task's workflow status. Stored as snake_case text (<c>open</c>, <c>in_progress</c>, ...).</summary>
public enum ItemStatus
{
    Open,
    InProgress,
    Waiting,
    Deferred,
    Watch,
    Done,
    Dropped
}