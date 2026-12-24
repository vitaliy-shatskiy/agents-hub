using System.Globalization;
using AgentsHub.Ubt.Domain;

namespace AgentsHub.Ubt;

/// <summary>Which organisations: every one, the personal ones or the work ones.</summary>
public enum DataScope
{
    All,
    Personal,
    Work
}

public enum AuthorKind
{
    Owner,
    Agent
}

/// <summary>
///     List orders. Number: project key (ordinal), then number. UpdatedDesc: UpdatedAt desc, Id desc. Priority: P0 first,
///     then UpdatedAt desc, Id desc (the board's order). Newest: CreatedAt desc, Id desc.
/// </summary>
public enum TaskOrder
{
    Number,
    UpdatedDesc,
    Priority,
    Newest
}

/// <summary>A filter of the site's list; null or empty = no condition.</summary>
/// <remarks>
/// <c>Statuses</c> are display statuses (<c>open</c> excludes a blocked task). All <c>Labels</c> must be present.
/// <c>ChangedBy</c> and <c>ChangedBySession</c> look at the latest task log row. <c>Ids</c> is for the hub's own callers only.
/// </remarks>
public sealed record TaskFilter(
    IReadOnlyList<string>? ProjectKeys = null,
    DataScope Org = DataScope.All,
    IReadOnlyList<string>? Statuses = null,
    IReadOnlyList<string>? Types = null,
    IReadOnlyList<Priority>? Priorities = null,
    IReadOnlyList<TaskSize>? Sizes = null,
    IReadOnlyList<string>? Labels = null,
    bool ReadyOnly = false,
    bool BlockedOnly = false,
    DateTimeOffset? ChangedSince = null,
    AuthorKind? ChangedBy = null,
    string? ChangedBySession = null,
    string? Text = null,
    IReadOnlyList<long>? Ids = null);

/// <summary>The keyset position of a row in any order.</summary>
public sealed record TaskKey(
    string ProjectKey,
    long Number,
    Priority Priority,
    DateTimeOffset UpdatedAt,
    DateTimeOffset CreatedAt,
    long Id)
{
    public static TaskKey Of(TaskView t)
    {
        return new TaskKey(t.ProjectKey, NumberOf(t.DisplayId), t.Priority, t.UpdatedAt, t.CreatedAt, t.Id);
    }

    private static long NumberOf(string displayId)
    {
        return long.Parse(displayId.AsSpan(displayId.LastIndexOf('-', StringComparison.Ordinal) + 1), CultureInfo.InvariantCulture);
    }
}

/// <param name="Total">Every task the filter matches (not only after the cursor): the footer's number.</param>
public sealed record TaskSlice(IReadOnlyList<TaskView> Tasks, int Total, bool HasMore);

/// <summary><param name="ByStatus">Display status to count.</param> <param name="ByBoardColumn">A blocked in-progress task counts under in_progress.</param></summary>
public sealed record TaskCounts(
    int Total,
    IReadOnlyDictionary<string, int> ByStatus,
    IReadOnlyDictionary<string, int> ByBoardColumn);