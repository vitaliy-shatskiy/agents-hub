using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.FirstInstall;

/// <summary>
///     Points <c>bin\current</c> at the published version only once the service serves, then checks the way to the CLI is
///     closed.
/// </summary>
internal static class LinkStep
{
    public static FirstInstallStep Step { get; } = new("link to the installed version", Probe, (run, _) => Task.FromResult(Link(run)));

    private static IReadOnlyList<JournalObject> Probe(FirstInstallRun run)
    {
        var current = Path.Join(run.Options.BinRoot, CurrentLink.Name);
        var old = run.Machine.Links.Read(current);
        return [new JournalObject(ObjectKinds.Link, current, old is not null, null, old?.Target is { } target ? [target] : [])];
    }

    private static string? Link(FirstInstallRun run)
    {
        var binRoot = run.Options.BinRoot;
        if (CurrentLink.Set(run.Machine, binRoot, run.Stage, run.Request.NewId) is { } refused)
            return refused;
        return run.Request.CliPath.Problem(binRoot, run.Stage) is { } problem
            ? $@"{problem}; do not put {Path.Join(binRoot, CurrentLink.Name, "cli")} on PATH"
            : null;
    }
}
