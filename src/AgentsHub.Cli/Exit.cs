namespace AgentsHub.Cli;

/// <summary>
///     Exit codes: 0 ok, 1 refused (validation, conflict, not found, cycle), 2 could not run (bad arguments, hub
///     unavailable).
/// </summary>
public static class Exit
{
    public const int Ok = 0;
    public const int Refused = 1;
    public const int CouldNotRun = 2;

    /// <summary><c>memory flipped</c> only: a listed directory is flipped. Distinct from a refusal.</summary>
    public const int Flipped = 3;
}
