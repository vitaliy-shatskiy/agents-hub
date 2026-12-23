using System.Globalization;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.UpgradeFinish;

/// <summary>
///     Whether an installed build has the preflight verb, asked with no copy and a short timeout: a build without the verb
///     starts a whole hub (confined to a file of its own) and would otherwise run until the preflight's long timeout.
/// </summary>
public static class PreflightVerbProbe
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private const string LinePrefix = "preflight: ";

    /// <summary>Reports the probe's directory too when it stayed.</summary>
    public static async Task<VerbProbeResult> ProbeAsync(InstallMachine machine, string binDir, string dataDir, string exe, string pipeName,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(machine);
        if (CliTrust.Refusal(machine, exe, binDir) is { } refusal)
            return new VerbProbeResult($"it may not run elevated: {refusal}", null);
        var files = machine.Files;
        var id = Guid.NewGuid().ToString("N");
        var dir = Path.Join(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDir)), "preflight", id);
        string? problem;
        string? warning;
        try
        {
            files.CreateDirectory(Path.GetDirectoryName(dir)!); // dir is <DataDir>\preflight\<id>: it has a parent
            files.CreateDirectory(dir);
            var run = await HubCli.RunAsync(machine, binDir, exe, ["preflight"],
                HubPreflight.ChildSettings(Path.Join(dir, "probe.db"), pipeName, id), dir, Timeout, ct).ConfigureAwait(false);
            if (run.TimedOut)
                problem = string.Create(CultureInfo.InvariantCulture,
                    $"{exe} has no preflight verb: 'preflight' did not answer within {Timeout.TotalSeconds:0} s");
            else
                problem = Said(run)
                    ? null
                    : string.Create(CultureInfo.InvariantCulture,
                        $"{exe} has no preflight verb: 'preflight' with no copy exited {run.ExitCode} without a '{LinePrefix}' line");
        }
        finally
        {
            // a cancellation unwinds through here too: the delete is best effort either way
            warning = Remove(files, dir);
        }

        return new VerbProbeResult(problem, warning);
    }

    private static bool Said(ProcessResult run)
    {
        return run.ExitCode == 2 && $"{run.Error}\n{run.Output}".Split('\n').Any(l => l.StartsWith(LinePrefix, StringComparison.Ordinal));
    }

    /// <summary>A failed delete never changes the verdict; the directory left is named.</summary>
    private static string? Remove(IFiles files, string dir)
    {
        try
        {
            if (files.Stat(dir) is not null)
                files.DeleteTree(dir);
            return null;
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            return $"warning: the probe's directory {dir} could not be removed ({StepFailure.Message(e)}): delete it by hand";
        }
    }
}
