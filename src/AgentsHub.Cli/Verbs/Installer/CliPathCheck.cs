using AgentsHub.Install.FirstInstall;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary>
///     Whether <c>bin\current\cli</c> may go on PATH: only SYSTEM and Administrators may change anything from <c>bin</c>
///     down, and the CLI there must pass <see cref="CliTrust.Refusal" />.
/// </summary>
public sealed class CliPathCheck(InstallMachine machine) : ICliPathCheck
{
    private static readonly string[] Writers = [WellKnownSids.LocalSystem, WellKnownSids.Administrators];

    public string? Problem(string binDir, string versionDir)
    {
        var stable = Path.Join(binDir, "current", "cli");
        foreach (var path in new[] { binDir, Path.Join(binDir, "current"), versionDir })
            if (WriteAccess.Problem(machine.AccessControl, path, Writers) is { } problem)
                return $"{problem}; do not put {stable} on PATH";
        var cli = Path.Join(Path.TrimEndingDirectorySeparator(Path.GetFullPath(versionDir)), "cli");
        if (machine.Files.Stat(cli) is not { IsDirectory: true })
            return $"{cli} is not there; do not put {stable} on PATH";
        var problems = Below(cli).Select(p => WriteAccess.Problem(machine.AccessControl, p, Writers)).OfType<string>().ToList();
        if (problems.Count > 0)
            return $"{problems[0]}{(problems.Count > 1 ? $" (and {problems.Count - 1} more)" : "")}; do not put {stable} on PATH";
        return CliTrust.Refusal(machine, Path.Join(stable, "aghub.exe"), binDir);
    }

    /// <summary>The directory and every entry below it; a link is listed, never entered.</summary>
    private IEnumerable<string> Below(string dir)
    {
        yield return dir;
        foreach (var entry in machine.Files.List(dir))
        {
            if (machine.Files.Stat(entry) is { IsDirectory: true, IsReparsePoint: false })
            {
                foreach (var below in Below(entry))
                    yield return below;
            }
            else
            {
                yield return entry;
            }
        }
    }
}
