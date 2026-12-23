namespace AgentsHub.Sessions.HookPerf;

/// <summary>
///     One hook verb at one load bucket: runs and p95 wall ms this week and in the baseline (null: no run).
/// </summary>
public sealed record HookPerfVerb(
    string Verb,
    string Load,
    int Runs,
    double? P95,
    int BaselineRuns,
    double? BaselineP95,
    bool Regressed);
