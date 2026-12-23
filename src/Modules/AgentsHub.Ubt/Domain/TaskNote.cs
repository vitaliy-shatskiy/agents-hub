using AgentsHub.Storage;

namespace AgentsHub.Ubt.Domain;

/// <summary>A note on a task; its author is the provenance of its log row.</summary>
[LogEntity("note")]
public sealed class TaskNote : ILogged, IOrgScoped, IProjectScoped
{
    public long TaskId { get; set; }
    public string Text { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Hidden by an undo of its create: left out of every read but history.</summary>
    public bool HiddenByUndo { get; set; }

    public long Id { get; set; }

    public long Revision { get; set; }
    public long OrgId { get; set; }
    public long ProjectId { get; set; }
}