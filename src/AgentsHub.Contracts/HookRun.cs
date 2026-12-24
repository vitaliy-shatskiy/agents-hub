namespace AgentsHub.Contracts;

/// <summary>
///     One live hook run (<see cref="HookRunJournal" />): its verb, wall milliseconds since its process started
///     (<paramref name="Ms" />) and since its budget started (<paramref name="RunMs" />), the process's CPU milliseconds,
///     the machine's CPU load in percent over the run (null: too short to tell), the power state (<c>mains</c>,
///     <c>eco</c>, <c>battery</c>, <c>unknown</c>) and whether its budget cut it.
/// </summary>
public sealed record HookRun(
    DateTime At,
    string Verb,
    double Ms,
    double RunMs,
    double? CpuMs,
    double? Load,
    string Power,
    bool Cut);
