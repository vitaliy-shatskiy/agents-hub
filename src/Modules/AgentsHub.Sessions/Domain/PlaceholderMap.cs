using AgentsHub.Storage;

namespace AgentsHub.Sessions.Domain;

/// <summary>An offline placeholder and the task its replay created; acknowledged once its session was told.</summary>
[LogEntity("placeholder")]
public sealed class PlaceholderMap : ILogged
{
    public string Placeholder { get; set; } = "";

    public long TaskId { get; set; }

    /// <summary>The session that created the placeholder; null when unknown.</summary>
    public string? SessionKey { get; set; }

    public DateTimeOffset? AckedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
}