using System.Runtime.Versioning;
using AgentsHub.Install.Machine;
using AgentsHub.TestSupport;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>Windows' own icacls on a twin inside the test's folder: the measure of the adapter.</summary>
[SupportedOSPlatform("windows")]
internal static class Icacls
{
    /// <summary>Runs <c>icacls path args /Q</c>; <paramref name="path" /> may end in <c>\*</c>.</summary>
    public static Task RunAsync(AclFolder folder, string path, params string[] args)
    {
        Assert.StartsWith(folder.Root + Path.DirectorySeparatorChar, path, StringComparison.OrdinalIgnoreCase);
        return RunToEndAsync(Path.Join(Environment.SystemDirectory, "icacls.exe"), [path, .. args, "/Q"], TestTimeouts.Hang);
    }

    /// <summary>Runs the program to exit code 0; one that outlives <paramref name="timeout" /> is killed and fails the test.</summary>
    internal static async Task RunToEndAsync(string file, string[] args, TimeSpan timeout)
    {
        var request = new ProcessRequest(file, args, null, new Dictionary<string, string?>(StringComparer.Ordinal), [], timeout);
        var result = await new WindowsProcesses(TimeProvider.System).RunAsync(request, TestContext.Current.CancellationToken);
        var call = $"{file} {string.Join(' ', args)}";
        Assert.False(result.TimedOut, $"{call} hangs: killed after {timeout}");
        Assert.True(result.ExitCode == 0, $"{call}: exit {result.ExitCode}: {result.Error}");
    }
}
