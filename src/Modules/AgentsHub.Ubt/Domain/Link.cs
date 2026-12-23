using AgentsHub.Storage;

namespace AgentsHub.Ubt.Domain;

/// <summary>
///     A typed link <c>From &lt;Type&gt; To</c>; org and project are the <c>From</c> task's. Removal sets
///     <see cref="IsRemoved" />.
/// </summary>
[LogEntity("link")]
public sealed class Link : ILogged, IOrgScoped, IProjectScoped
{
    public long FromTaskId { get; set; }
    public long ToTaskId { get; set; }

    /// <summary>A <see cref="LinkTypes" /> name: lower-kebab, 2-40 characters.</summary>
    public string Type { get; set; } = "";

    public bool IsRemoved { get; set; }

    /// <summary>Removed by an undo of its create; <see cref="IsRemoved"/> is set too.</summary>
    public bool HiddenByUndo { get; set; }

    public long Id { get; set; }

    public long Revision { get; set; }
    public long OrgId { get; set; }
    public long ProjectId { get; set; }
}