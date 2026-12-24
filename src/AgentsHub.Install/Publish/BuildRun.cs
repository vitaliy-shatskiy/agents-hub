using System.Globalization;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Publish;

/// <summary>One build tool run in the checkout; a failure is a reason naming the step and what the tool said, never an exception.</summary>
public static class BuildRun
{
    private const int SaidLines = 10;

    /// <summary>
    ///     Removed from the build's environment: <c>dotnet run</c> leaves them set, and they point at the parent's SDK, not the
    ///     one the checkout's global.json picks.
    /// </summary>
    private static readonly string[] ParentSdkVariables = ["MSBuild", "DOTNET_HOST_PATH"];

    /// <summary>Null when the tool exited 0.</summary>
    public static async Task<string?> RunAsync(IProcesses processes, string tool, IReadOnlyList<string> arguments,
        string repo, IReadOnlyDictionary<string, string?> environment, string what, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(processes);
        var result = await processes.RunAsync(new ProcessRequest(tool, arguments, repo, environment, ParentSdkVariables, null), ct)
            .ConfigureAwait(false);
        if (result.TimedOut)
            return $"{what} timed out";
        return result.ExitCode == 0
            ? null
            : string.Join("\n  ", Said(result).Prepend(string.Create(CultureInfo.InvariantCulture, $"{what} exited {result.ExitCode}")));
    }

    /// <summary>The first distinct error lines, else the end of the output.</summary>
    private static IEnumerable<string> Said(ProcessResult result)
    {
        var lines = $"{result.Output}\n{result.Error}"
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var errors = lines.Where(l => l.Contains(": error ", StringComparison.Ordinal)).Distinct(StringComparer.Ordinal)
            .Take(SaidLines).ToList();
        return errors.Count > 0 ? errors : lines.TakeLast(SaidLines);
    }
}
