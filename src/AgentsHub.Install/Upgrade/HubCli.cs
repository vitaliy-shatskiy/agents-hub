using System.Globalization;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     Runs a hub build's CLI or core from the elevated installer: never found by PATH, refused unless
///     <see cref="CliTrust.Refusal" /> passes, and without any variable a user can set unelevated to make a .NET process
///     load other code or another runtime.
/// </summary>
public static class HubCli
{
    public static readonly IReadOnlyList<string> RemovedPrefixes = ["DOTNET_", "COMPlus_", "CORECLR_", "COREHOST_"];

    /// <summary>Throws when the image may not run elevated; a null timeout waits as long as it takes.</summary>
    public static Task<ProcessResult> RunAsync(InstallMachine machine, string binDir, string exe, IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?> set, string workingDirectory, TimeSpan? timeout, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(machine);
        if (CliTrust.Refusal(machine, exe, binDir) is { } refusal)
            throw new InvalidOperationException($"the CLI may not run elevated: {refusal}");
        return machine.Processes.RunAsync(new ProcessRequest(exe, arguments, workingDirectory, set, RemovedPrefixes, timeout), ct);
    }

    /// <summary>
    ///     Runs the version's CLI on <paramref name="pipe" />; throws unless it exits 0, a <see cref="TimeoutException" /> past
    ///     <paramref name="timeout" /> (null: no limit).
    /// </summary>
    public static async Task<ProcessResult> CheckAsync(InstallMachine machine, string binDir, string versionDir,
        IReadOnlyList<string> arguments, string pipe, TimeSpan? timeout, CancellationToken ct)
    {
        var cli = Path.Join(versionDir, "cli", "aghub.exe");
        var run = await RunAsync(machine, binDir, cli, arguments,
            new Dictionary<string, string?>(StringComparer.Ordinal) { [Hooks.HubClient.PipeVariable] = pipe }, binDir, timeout, ct)
            .ConfigureAwait(false);
        if (run.TimedOut)
            throw new TimeoutException(string.Create(CultureInfo.InvariantCulture,
                $"aghub {string.Join(' ', arguments)} did not answer within {timeout?.TotalSeconds:0} s"));
        if (run.ExitCode != 0)
            throw new InvalidOperationException(
                $"aghub {string.Join(' ', arguments)} exited {run.ExitCode}: {string.Join(' ', new[] { run.Error, run.Output }.Where(t => t.Length > 0)).Trim()}");
        return run;
    }
}
