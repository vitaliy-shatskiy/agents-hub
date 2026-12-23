using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Paths;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary>The checkout an install builds (git HEAD and changes) and the toolchain on PATH.</summary>
public static class CheckoutReader
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(60);

    /// <summary>The checkout above <paramref name="imageDir" />: the nearest directory holding <c>AgentsHub.slnx</c>; null when none does.</summary>
    public static string? Above(string imageDir)
    {
        for (var dir = new DirectoryInfo(imageDir); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Join(dir.FullName, "AgentsHub.slnx")))
                return dir.FullName;
        return null;
    }

    public static async Task<CheckoutFacts> ReadAsync(InstallMachine machine, string repo, string? path, string? pathExt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(machine);
        var git = ExecutablePaths.OnPath("git", path, pathExt) ?? throw new InvalidOperationException("git not found on PATH: the install reads the checkout's HEAD");
        var head = await GitAsync(machine, git, repo, ["rev-parse", "--short", "HEAD"], ct).ConfigureAwait(false);
        var status = await GitAsync(machine, git, repo, ["status", "--porcelain"], ct).ConfigureAwait(false);
        var dirty = status.Split('\n').Count(l => l.Trim().Length > 0);
        return new CheckoutFacts(repo, head.Trim(), dirty, ExecutablePaths.OnPath("dotnet", path, pathExt) is not null,
            ExecutablePaths.OnPath("pnpm", path, pathExt) is not null);
    }

    private static async Task<string> GitAsync(InstallMachine machine, string git, string repo, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        var run = await machine.Processes.RunAsync(new ProcessRequest(git, ["-C", repo, .. arguments], repo,
            new Dictionary<string, string?>(StringComparer.Ordinal), [], GitTimeout), ct).ConfigureAwait(false);
        return run.ExitCode == 0
            ? run.Output
            : throw new InvalidOperationException($"git {string.Join(' ', arguments)} in {repo} exited {run.ExitCode}: {run.Error.Trim()}");
    }
}
