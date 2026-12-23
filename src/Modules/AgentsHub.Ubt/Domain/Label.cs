using AgentsHub.Storage;

namespace AgentsHub.Ubt.Domain;

/// <summary>A label name, <c>^[a-z][a-z0-9-]{1,39}$</c>, created on first use.</summary>
[LogEntity("label")]
public sealed class Label : ILogged
{
    public string Name { get; set; } = "";
    public long Id { get; set; }
    public long Revision { get; set; }
}