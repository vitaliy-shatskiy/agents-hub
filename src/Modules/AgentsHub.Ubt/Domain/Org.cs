using AgentsHub.Storage;

namespace AgentsHub.Ubt.Domain;

/// <summary>An organisation; its log rows carry its own id as <c>OrgId</c>.</summary>
[LogEntity("org")]
public sealed class Org : ILogged, IOrgScoped
{
    public string Name { get; set; } = "";
    public DataClass DataClass { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }

    long IOrgScoped.OrgId => Id;
}