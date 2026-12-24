using AgentsHub.Storage;

namespace AgentsHub.Atlas.Domain;

/// <summary>
///     A generation's counts for one memory-card slot, so a read whose scope does not see the card can take them off.
/// </summary>
[LogEntity("atlas-generation-slot")]
public sealed class AtlasGenerationSlot : ILogged, IOrgScoped
{
    public long GenerationId { get; set; }

    /// <summary>The card's path key, folded as path keys compare, so a read matches hidden sources in SQL.</summary>
    public string SourcePath { get; set; } = "";

    public int Slots { get; set; }
    public int Added { get; set; }
    public int Removed { get; set; }
    public int Dropped { get; set; }
    public int AttrsChanged { get; set; }

    public long Id { get; set; }

    public long Revision { get; set; }
    public long OrgId { get; set; }
}
