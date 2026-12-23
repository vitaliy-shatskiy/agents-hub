using AgentsHub.Storage;

namespace AgentsHub.Ubt.Domain;

/// <summary>A label on a task; removal sets <see cref="IsRemoved" />.</summary>
[LogEntity("task-label")]
public sealed class TaskLabel : ILogged, IOrgScoped, IProjectScoped
{
    public long TaskId { get; set; }
    public long LabelId { get; set; }
    public bool IsRemoved { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
    public long OrgId { get; set; }
    public long ProjectId { get; set; }
}