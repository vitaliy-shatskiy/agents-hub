using AgentsHub.Storage;

namespace AgentsHub.Memory.Domain;

/// <summary>A hub edit that a file edit of the same card overrode (<c>mem_Conflict</c>): the file wins, both wordings are kept.</summary>
/// <remarks>Never deleted, closed by <c>ResolvedAt</c>.</remarks>
[LogEntity("conflict")]
public sealed class FileConflict : ILogged, IOrgScoped
{
    public const string FileEditApplied = "conflict - file edit applied";

    /// <summary>Content a write race displaced and could not put back; the kept files' paths follow. No fact on either side.</summary>
    public const string ContentKept = "notice - content kept beside the card for review at";

    public long CardId { get; set; }

    /// <summary>The hub's fact, retired by the file edit; null when the hub's change was a retirement or facts could not be compared.</summary>
    public long? HubFactId { get; set; }

    public long? FileFactId { get; set; }

    /// <summary>
    ///     The hub's wording that was overridden (text, then why and how, one per line); empty when the hub had retired
    ///     the fact.
    /// </summary>
    public string HubText { get; set; } = "";

    /// <summary>The file's wording that was applied; empty when the file dropped the fact.</summary>
    public string FileText { get; set; } = "";

    public string Notice { get; set; } = "";

    public DateTimeOffset DetectedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }

    public long Id { get; set; }
    public long Revision { get; set; }

    /// <summary>The strictest of the card's organisation and the overridden fact's.</summary>
    public long OrgId { get; set; }
}