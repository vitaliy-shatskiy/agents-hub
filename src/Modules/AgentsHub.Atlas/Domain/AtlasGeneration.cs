using AgentsHub.Storage;

namespace AgentsHub.Atlas.Domain;

/// <summary>
/// One push or refresh run that wrote the Atlas (D169), kept across restarts. Its counts per organisation are
/// AtlasGenerationOrg rows, so a read shows only what its scope sees; Problems and Notes are the whole run's.
/// </summary>
[LogEntity("atlas-generation")]
public sealed class AtlasGeneration : ILogged
{
    public const string ByPush = "push", ByRefresh = "refresh";

    /// <summary>When the run started writing: an as-of instant between it and At is read at At (D170).</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>When the run's last slot was written.</summary>
    public DateTimeOffset At { get; set; }

    public string By { get; set; } = "";

    public int Slots { get; set; }
    public int Added { get; set; }
    public int Removed { get; set; }
    public int Dropped { get; set; }
    public int AttrsChanged { get; set; }

    /// <summary>The run's problems: those of the pushed snapshot and the slots the hub refused.</summary>
    public int Problems { get; set; }

    public int Notes { get; set; }

    /// <summary>The views the run's origins feed (AtlasViews.Format); null on old rows.</summary>
    public string? Views { get; set; }

    public long Id { get; set; }

    public long Revision { get; set; }
}