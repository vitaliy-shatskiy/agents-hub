using AgentsHub.Storage;

namespace AgentsHub.Sessions.Domain;

/// <summary>
/// The change-log position a project's last delivered capsule covered; it only moves forward.
/// Not IProjectScoped on purpose: a mark move is bookkeeping, not a change of the project's feed.
/// </summary>
[LogEntity("capsule-mark")]
public sealed class CapsuleMark : ILogged
{
    public long ProjectId { get; set; }

    public long LastSeenSeq { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }
}