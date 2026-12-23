using AgentsHub.Storage;

namespace AgentsHub.Ubt.Domain;

/// <summary>A project; its log rows carry its own id as <c>ProjectId</c>, so its feed includes its own changes.</summary>
[LogEntity("project")]
public sealed class Project : ILogged, IOrgScoped, IProjectScoped
{
    /// <summary>The display-id prefix, <c>^[A-Z][A-Z0-9]{1,9}$</c>.</summary>
    public string Key { get; set; } = "";

    public string Name { get; set; } = "";
    public string? Colour { get; set; }

    /// <summary>False for a project discovered automatically until the user confirms it.</summary>
    public bool Confirmed { get; set; }

    /// <summary>The number the next task gets; numbers are never reused.</summary>
    public long NextNumber { get; set; } = 1;

    public long Id { get; set; }

    public long Revision { get; set; }
    public long OrgId { get; set; }

    long IProjectScoped.ProjectId => Id;
}