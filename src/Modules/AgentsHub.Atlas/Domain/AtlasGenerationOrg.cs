using AgentsHub.Storage;

namespace AgentsHub.Atlas.Domain;

/// <summary>A generation's counts for one organisation; a read sums only those its scope sees.</summary>
[LogEntity("atlas-generation-org")]
public sealed class AtlasGenerationOrg : ILogged, IOrgScoped
{
    public long GenerationId { get; set; }
    public int Slots { get; set; }
    public int Added { get; set; }
    public int Removed { get; set; }
    public int Dropped { get; set; }
    public int AttrsChanged { get; set; }

    /// <summary>False: the run read for this organisation without counting for it, so no number is shown.</summary>
    public bool Counted { get; set; } = true;

    public long Id { get; set; }

    public long Revision { get; set; }
    public long OrgId { get; set; }
}