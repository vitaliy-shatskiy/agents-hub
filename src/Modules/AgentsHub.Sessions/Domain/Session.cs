using AgentsHub.Storage;

namespace AgentsHub.Sessions.Domain;

/// <summary>
///     An agent session registered by its start hook; ending it keeps the row, a later heartbeat reopens it.
/// </summary>
[LogEntity("session")]
public sealed class Session : ILogged
{
    public string SessionKey { get; set; } = "";

    public string? Account { get; set; }
    public string? Model { get; set; }
    public string? Agent { get; set; }

    /// <summary>The project of Cwd at the last start; null outside every registered repository.</summary>
    public long? ProjectId { get; set; }

    public string Cwd { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
}