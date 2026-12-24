using AgentsHub.Ubt.Domain;

namespace AgentsHub.Ubt;

/// <summary>A task to create, with its notes and <c>discovered-from</c> link in one transaction.</summary>
/// <remarks>
/// The link goes to <c>DiscoveredFrom</c>, else with <c>FromClaim</c> to the session's most recently changed claim.
/// A P0 or P1 task needs <c>Acceptance</c>.
/// </remarks>
public sealed record NewTask(
    string ProjectKey,
    string Title,
    string Type = "Task",
    Priority Priority = Priority.P2,
    TaskSize? Size = null,
    string? Description = null,
    IReadOnlyList<string>? Labels = null,
    ItemStatus Status = ItemStatus.Open,
    IReadOnlyList<string>? Notes = null,
    TaskRef? DiscoveredFrom = null,
    bool FromClaim = false,
    string? Acceptance = null);

public sealed record NewProject(string Org, DataClass DataClass, string Key, string Name, string? RepoPath = null);

public enum TaskField
{
    Size,
    Hours,
    Description,
    Design,
    Acceptance,
    DeferUntil,
    DueAt
}

/// <summary>Null leaves a field unchanged; <c>Clear</c> empties the named ones (both at once is refused).</summary>
public sealed record TaskPatch(
    string? Title = null,
    string? Type = null,
    Priority? Priority = null,
    TaskSize? Size = null,
    decimal? Hours = null,
    string? Description = null,
    string? Design = null,
    string? Acceptance = null,
    DateTimeOffset? DeferUntil = null,
    DateTimeOffset? DueAt = null,
    IReadOnlyList<TaskField>? Clear = null);

/// <summary>A task and the revision the caller saw (bulk writes, D104).</summary>
public sealed record TaskAt(TaskRef Ref, long Revision);

/// <summary>A page of tasks ordered by number, then internal id.</summary>
/// <remarks>
/// The next page starts after (<c>AfterNumber</c>, <c>AfterId</c>); numbers repeat across projects. <c>AfterId</c> 0 = after every
/// task with that number. <c>Grep</c> is a plain substring of title or description, ASCII case-insensitive.
/// </remarks>
public sealed record TaskQuery(
    string? ProjectKey,
    IReadOnlyList<ItemStatus>? Statuses,
    string? Label,
    int Limit = 50,
    long AfterNumber = 0,
    string? Grep = null,
    long AfterId = 0,
    string? ClaimedBy = null);

public sealed record TaskPage(IReadOnlyList<TaskView> Tasks, int Remaining);