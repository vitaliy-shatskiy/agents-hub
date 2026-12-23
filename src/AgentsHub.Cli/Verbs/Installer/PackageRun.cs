using System.Globalization;
using AgentsHub.Install;
using AgentsHub.Install.Package;
using AgentsHub.Install.Publish;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary><c>aghub install package</c>: a package of the checkout's commit. Writes below <c>--out</c> and the checkout's build output only.</summary>
public static class PackageRun
{
    /// <summary><paramref name="output" /> is taken from the current directory.</summary>
    public static async Task<VerbRun> RunAsync(InstallContext context, string version, string output, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var machine = context.Machine;
        if (CheckoutReader.Around(context) is not { } repo)
            return VerbRun.Block(VerbRun.Blocked, "no Agents Hub checkout above this aghub or the current directory: run it in a checkout");
        var checkout = await CheckoutReader.ReadAsync(machine, repo, context.Env("PATH"), context.Env("PATHEXT"), ct).ConfigureAwait(false);
        if (checkout.DirtyCount > 0)
            return VerbRun.Block(VerbRun.Blocked, string.Create(CultureInfo.InvariantCulture,
                $"{checkout.DirtyCount} uncommitted change(s) in {repo}: a package is made of a commit"));
        var tools = PublishTools.Find(context.Env("PATH"), context.Env("PATHEXT"));
        if (tools.Tools is not { } found)
            return VerbRun.Block(VerbRun.Blocked, $"{tools.Missing}");
        var commit = await CheckoutReader.CommitAsync(machine, repo, context.Env("PATH"), context.Env("PATHEXT"), ct).ConfigureAwait(false);
        return await new PackageBuilder(machine).RunAsync(new PackRequest(repo, commit, version, Path.GetFullPath(output, context.Host.CurrentDirectory), found,
            context.VsInstallerDir, context.Env("PATH")), ct).ConfigureAwait(false);
    }
}
