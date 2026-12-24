using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Publish;

/// <summary>
///     Builds the site in the checkout. The dist and the Atlas view bundle of an earlier build are removed first, so only this
///     build's files can ship.
/// </summary>
public static class WebBuild
{
    private static readonly IReadOnlyDictionary<string, string?> NoEnvironment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Holds persisted-operations.json, which the core's GraphQL reads beside the site.</summary>
    public static string Dist(string repo)
    {
        return Path.Combine(repo, "web", "apps", "web", "dist");
    }

    /// <summary>The bundle <c>aghub atlas view</c> runs under Node.</summary>
    public static string AtlasViewBundle(string repo)
    {
        return Path.Combine(repo, "web", "packages", "atlas-cli", "dist", "atlas-view.mjs");
    }

    /// <summary>Null when the dist and the bundle are complete and consistent.</summary>
    public static async Task<string?> RunAsync(InstallMachine machine, string repo, string pnpm, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(machine);
        var web = Path.Combine(repo, "web");
        var dist = Dist(repo);
        var atlasView = AtlasViewBundle(repo);
        if (machine.Files.Stat(dist) is not null)
            machine.Files.DeleteTree(dist);
        if (machine.Files.Stat(atlasView) is not null)
            machine.Files.Delete(atlasView);
        var failed = await BuildRun.RunAsync(machine.Processes, pnpm, ["--dir", web, "install", "--frozen-lockfile"], repo,
                         NoEnvironment, "pnpm install --frozen-lockfile", ct).ConfigureAwait(false) ??
                     await BuildRun.RunAsync(machine.Processes, pnpm, ["--dir", web, "build"], repo, NoEnvironment,
                         "pnpm build (design sync, relay, vite)", ct).ConfigureAwait(false);
        if (failed is not null)
            return failed;
        var missing = new[] { "index.html", PersistedIds.MapFile }
            .FirstOrDefault(f => machine.Files.Stat(Path.Combine(dist, f)) is not { IsDirectory: false });
        if (missing is not null)
            return $"the web build wrote no {missing} into {dist}";
        if (PersistedIds.Problem(machine.Files, dist) is { } problem)
            return problem;
        return machine.Files.Stat(atlasView) is { IsDirectory: false }
            ? null
            : $@"the web build wrote no {atlasView} (web\packages\atlas-cli)";
    }
}
