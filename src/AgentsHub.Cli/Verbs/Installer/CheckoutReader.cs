using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Paths;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary>The checkout an install builds (git HEAD and changes) and the toolchain on PATH.</summary>
public static class CheckoutReader
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(60);

    /// <summary>The checkout above the running aghub, else above the current directory; null when there is none.</summary>
    public static string? Around(InstallContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var files = context.Machine.Files;
        // the image of "dotnet aghub.dll" is dotnet.exe: then only the base directory tells where this aghub lies
        return Above(files, Path.GetDirectoryName(context.Machine.Processes.Current().ImagePath)) ??
               Above(files, Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)) ?? Above(files, context.Host.CurrentDirectory);
    }

    /// <summary>The nearest directory holding <c>AgentsHub.slnx</c>, from <paramref name="dir" /> up; null when none does.</summary>
    private static string? Above(IFiles files, string? dir)
    {
        for (; dir is not null; dir = Path.GetDirectoryName(dir))
            if (files.Stat(Path.Join(dir, "AgentsHub.slnx")) is { IsDirectory: false })
                return dir;
        return null;
    }

    public static async Task<CheckoutFacts> ReadAsync(InstallMachine machine, string repo, string? path, string? pathExt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(machine);
        var git = Git(path, pathExt);
        var head = await GitAsync(machine, git, repo, ["rev-parse", "--short", "HEAD"], ct).ConfigureAwait(false);
        var status = await GitAsync(machine, git, repo, ["status", "--porcelain"], ct).ConfigureAwait(false);
        var dirty = status.Split('\n').Count(l => l.Trim().Length > 0);
        return new CheckoutFacts(repo, head.Trim(), dirty, ExecutablePaths.OnPath("dotnet", path, pathExt) is not null,
            ExecutablePaths.OnPath("pnpm", path, pathExt) is not null);
    }

    /// <summary>The full id of HEAD.</summary>
    public static async Task<string> CommitAsync(InstallMachine machine, string repo, string? path, string? pathExt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(machine);
        return (await GitAsync(machine, Git(path, pathExt), repo, ["rev-parse", "HEAD"], ct).ConfigureAwait(false)).Trim();
    }

    private static string Git(string? path, string? pathExt)
    {
        return ExecutablePaths.OnPath("git", path, pathExt) ??
               throw new InvalidOperationException("git not found on PATH: the install reads the checkout's HEAD");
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
