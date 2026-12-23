namespace AgentsHub.Sessions.HookPerf;

/// <summary>One weekly hook speed report; Outcome is ok, no-data or failed (the journal could not be read).</summary>
public sealed record HookPerfResult(
    DateTimeOffset At,
    string Outcome,
    string? Reason,
    IReadOnlyList<HookPerfVerb> Verbs,
    int Malformed,
    IReadOnlyList<string> Tasks)
{
    public const string OutcomeOk = "ok", OutcomeNoData = "no-data", OutcomeFailed = "failed";
}
