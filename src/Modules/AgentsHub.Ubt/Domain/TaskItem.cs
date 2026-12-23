using AgentsHub.Storage;

namespace AgentsHub.Ubt.Domain;

/// <summary>A task of any type (Epic, Story, Task, Bug, ...); dropped, never deleted.</summary>
[LogEntity("task")]
public sealed class TaskItem : ILogged, IOrgScoped, IProjectScoped
{
    /// <summary>The project-local number of the display id <c>KEY-Number</c>.</summary>
    public long Number { get; set; }

    /// <summary>Free text matching <c>^[A-Z][A-Za-z]{1,29}$</c>.</summary>
    public string Type { get; set; } = "";

    public string Title { get; set; } = "";
    public ItemStatus Status { get; set; }

    /// <summary>Derived from readiness links; shown as <c>blocked</c> while the status is open or in progress.</summary>
    public bool IsBlocked { get; set; }

    public Priority Priority { get; set; } = Priority.P2;
    public TaskSize? Size { get; set; }
    public decimal? Hours { get; set; }
    public string? Description { get; set; }
    public string? Design { get; set; }
    public string? Acceptance { get; set; }
    public DateTimeOffset? DeferUntil { get; set; }
    public DateTimeOffset? DueAt { get; set; }
    public string? ExternalSystem { get; set; }
    public string? ExternalId { get; set; }

    public string? ClaimedBy { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }
    public string? ClosedReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
    public long OrgId { get; set; }
    public long ProjectId { get; set; }
}