using System.Diagnostics;

namespace AgentsHub.Hooks;

/// <summary>
///     The hooks' one place that starts a child process (<see cref="HookHost.RunProcess" />'s default); an architecture
///     test refuses a <see cref="Process" /> start anywhere else in AgentsHub.Hooks, so a test seam counts every start.
/// </summary>
public static class HookProcess
{
    /// <summary>
    ///     Starts <paramref name="info" /> (stdout and stderr redirected) and waits for its end. Throws
    ///     <see cref="InvalidOperationException" /> or a <see cref="System.ComponentModel.Win32Exception" /> when it does not
    ///     start; on cancellation kills the process tree and throws <see cref="OperationCanceledException" />.
    /// </summary>
    public static async Task<ProcessRun> RunAsync(ProcessStartInfo info, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(info);
        using var process = Process.Start(info) ??
                            throw new InvalidOperationException($"{info.FileName} did not start");
        try
        {
            var stdout = process.StandardOutput.ReadToEndAsync(ct);
            // drained so a full stderr pipe never blocks the child; its text is not used
            _ = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            return new ProcessRun(process.ExitCode, await stdout.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            throw;
        }
    }
}
