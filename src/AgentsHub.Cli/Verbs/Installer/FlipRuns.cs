using AgentsHub.Install;
using AgentsHub.Install.Flip;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Settings;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary>
///     The flip verbs: runs on the installed hub's data directory and account. A missing service or
///     account blocks the run.
/// </summary>
public static class FlipRuns
{
    public static Task<VerbRun> GrantAsync(InstallContext context, string directory, bool apply, CancellationToken ct)
    {
        return WithSetupAsync(context, (setup, hub) => Task.FromResult(FlipGrantRun.Run(setup, Roots(hub), directory, apply)));
    }

    public static Task<VerbRun> RevokeAsync(InstallContext context, string directory, bool apply, CancellationToken ct)
    {
        return WithSetupAsync(context, (setup, hub) => FlipRevokeRun.RunAsync(setup, hub.Ask(context.Machine), directory, apply, ct));
    }

    public static Task<VerbRun> RestoreAsync(InstallContext context, string entry, bool apply, CancellationToken ct)
    {
        return WithSetupAsync(context, (setup, hub) => RestoreAccessRun.RunAsync(setup, hub.Ask(context.Machine), entry, apply, ct));
    }

    public static Task<VerbRun> AcceptAsync(InstallContext context, string entry, bool apply, CancellationToken ct)
    {
        return WithSetupAsync(context, (setup, _) => Task.FromResult(FlipAcceptRun.Run(setup, entry, apply)));
    }

    private static Task<VerbRun> WithSetupAsync(InstallContext context, Func<FlipSetup, InstalledHub, Task<VerbRun>> run)
    {
        ArgumentNullException.ThrowIfNull(context);
        var machine = context.Machine;
        var hub = InstalledHub.Read(machine, context.Defaults);
        if (hub.Service.Facts is null)
            return Task.FromResult(VerbRun.Block(VerbRun.Blocked,
                $"service {RegisteredService.Name} is not installed: the flip verbs run on the installed hub"));
        if (hub.DataDirRefusal is { } refusal)
            return Task.FromResult(VerbRun.Block(VerbRun.Blocked, refusal));
        if (hub.Account is not { } name || machine.Accounts.Find(name) is not { } account)
            return Task.FromResult(VerbRun.Block(VerbRun.Blocked, $"the account {hub.Account} of service {RegisteredService.Name} does not exist"));
        var sids = new GrantOptions(hub.DataDir, null, null, null, [], account.Sid, InstallContext.AccountGroups, null, null, context.GitContainerSid,
                InstallContext.Commands)
            .AccountSids;
        return run(new FlipSetup(new GrantGuard(machine, context.Places), hub.DataDir, account.Sid, sids), hub);
    }

    private static IReadOnlyList<MemoryRoot> Roots(InstalledHub hub)
    {
        return [.. SettingLines.MemoryRoots(hub.Service.Environment).Select(r => new MemoryRoot(r.Index, r.Path, r.Org, r.RepoPath))];
    }
}
