namespace AgentsHub.Atlas;

public sealed record AtlasSourceCheckView(
    long Id,
    DateTimeOffset At,
    AtlasView View,
    string Outcome,
    int SourcesChanged,
    string? Reason,
    long OrgId);
