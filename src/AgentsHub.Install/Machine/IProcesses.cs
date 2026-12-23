namespace AgentsHub.Install.Machine;

/// <summary>
///     Processes and the children the installer runs: no window, output captured, a timeout kills the tree. An exit is
///     waited on the process handle, so a reused id is never taken for the process that exited.
/// </summary>
public interface IProcesses
{
    CurrentProcess Current();

    /// <summary>Null when none runs.</summary>
    ProcessFacts? Find(int id);

    IReadOnlyList<ProcessFacts> Running();

    /// <summary>
    ///     False when the process still runs after <paramref name="timeout" />. A process gone already, or a reused id, counts
    ///     as exited.
    /// </summary>
    Task<bool> WaitForExitAsync(int id, DateTimeOffset startedUtc, TimeSpan timeout, CancellationToken ct);

    /// <summary>Kills the child's tree at the request's timeout.</summary>
    Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken ct);
}
