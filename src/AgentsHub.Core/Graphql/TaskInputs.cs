using System.ComponentModel;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>The list's filter; null or empty = no condition. <see cref="Statuses" /> are display statuses.</summary>
[GraphQLName("TaskFilterInput")]
public sealed class TaskFilterInput
{
    public IReadOnlyList<string>? Projects { get; init; }

    [DefaultValue(SiteOrgScope.All)] public SiteOrgScope Org { get; init; } = SiteOrgScope.All;

    public IReadOnlyList<SiteTaskStatus>? Statuses { get; init; }
    public IReadOnlyList<string>? Types { get; init; }
    public IReadOnlyList<Priority>? Priorities { get; init; }
    public IReadOnlyList<TaskSize>? Sizes { get; init; }

    /// <summary>Every one must be present.</summary>
    public IReadOnlyList<string>? Labels { get; init; }

    [DefaultValue(false)] public bool ReadyOnly { get; init; }

    [DefaultValue(false)] public bool BlockedOnly { get; init; }

    public DateTimeOffset? ChangedSince { get; init; }
    public AuthorKind? ChangedBy { get; init; }
    public string? ChangedBySession { get; init; }
    public string? Text { get; init; }

    /// <summary>The module's filter.</summary>
    internal TaskFilter ToFilter()
    {
        return new TaskFilter(Projects, Scope(Org), Statuses?.Select(SiteStatuses.Word).ToList(), Types, Priorities,
            Sizes, Labels,
            ReadyOnly, BlockedOnly, ChangedSince, ChangedBy, ChangedBySession, Text);
    }

    internal static DataScope Scope(SiteOrgScope org)
    {
        return org switch
        {
            SiteOrgScope.Personal => DataScope.Personal,
            SiteOrgScope.Work => DataScope.Work,
            _ => DataScope.All
        };
    }
}