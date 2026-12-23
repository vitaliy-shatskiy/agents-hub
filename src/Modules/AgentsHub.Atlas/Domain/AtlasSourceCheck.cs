using AgentsHub.Storage;

namespace AgentsHub.Atlas.Domain;

/// <summary>
/// One check of one view's sources for one organisation. Outcome is Changed, Unchanged or NotRun;
/// a check that did not run is never a pass.
/// </summary>
[LogEntity("atlas-source-check")]
public sealed class AtlasSourceCheck : ILogged, IOrgScoped
{
    public const string Changed = "changed", Unchanged = "unchanged", NotRun = "not-run";

    public DateTimeOffset At { get; set; }

    public string View { get; set; } = "";

    public string Outcome { get; set; } = "";

    /// <summary>Source files changed after the organisation's newest generation; 0 unless Changed.</summary>
    public int SourcesChanged { get; set; }

    public string? Reason { get; set; }

    public long Id { get; set; }
    public long Revision { get; set; }
    public long OrgId { get; set; }
}
