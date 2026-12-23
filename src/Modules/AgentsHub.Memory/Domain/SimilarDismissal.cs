using AgentsHub.Storage;

namespace AgentsHub.Memory.Domain;

/// <summary>A similar pair a reviewer chose to keep apart: the report no longer offers it. <c>FactA</c> is the lower id.</summary>
[LogEntity("similar-dismissal")]
public sealed class SimilarDismissal : ILogged, IOrgScoped
{
    public long FactA { get; set; }
    public long FactB { get; set; }

    public DateTimeOffset At { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }

    public long OrgId { get; set; }
}