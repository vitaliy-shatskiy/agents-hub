using AgentsHub.Install.Package;
using AgentsHub.Install.Plan;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary>
///     Finds what an install takes its build from: <c>--repo</c>, the package around the running aghub, the checkout above it,
///     the checkout above the current directory. A package needs no git, dotnet or pnpm, so none is looked for.
/// </summary>
public static class SourceReader
{
    public static async Task<SourceRead> ReadAsync(InstallContext context, InstallOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);
        var machine = context.Machine;
        if (options.Repo is null && PackageReader.RootOf(machine.Files, machine.Processes.Current().ImagePath) is { } root)
            return Package(context, options, root);
        return (options.Repo ?? CheckoutReader.Around(context)) is { } repo
            ? new SourceRead(await CheckoutReader.ReadAsync(machine, repo, context.Env("PATH"), context.Env("PATHEXT"), ct).ConfigureAwait(false), null)
            : new SourceRead(null, "no build to install: no package around this aghub (package.json beside its cli directory) and no checkout above it or " +
                                   @"the current directory: run cli\aghub.exe of an extracted package, run it in a checkout, or pass --repo <checkout>");
    }

    private static SourceRead Package(InstallContext context, InstallOptions options, string root)
    {
        var read = PackageReader.Read(context.Machine.Files, root);
        if (read.Package is not { } package)
            return new SourceRead(null, $"{read.Problem}: extract the package again");
        if (options.Version is { } asked && !string.Equals(asked, package.Manifest.Version, StringComparison.Ordinal))
            return new SourceRead(null, $"--version {asked} does not go with the package {root}: its version is {package.Manifest.Version}");
        return PackageRuntimes.Problem(context.Machine, package, context.ProgramFiles) is { } missing
            ? new SourceRead(null, missing)
            : new SourceRead(new PackageFacts(package), null);
    }
}
