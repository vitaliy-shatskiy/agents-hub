using AgentsHub.Install;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Restart;
using AgentsHub.Install.Settings;
using AgentsHub.Install.Uninstall;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary><c>aghub install uninstall</c> and <c>aghub install restart</c> on the installed hub.</summary>
public static class ServiceRuns
{
    /// <summary>Directories default to the registered ones, then to a first install's defaults.</summary>
    public static Task<VerbRun> UninstallAsync(InstallContext context, InstallOptions o, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(o);
        var machine = context.Machine;
        var hub = InstalledHub.Read(machine, context.Defaults);
        if (o.DataDir is null && hub.DataDirRefusal is { } refusal)
            return Task.FromResult(VerbRun.Block(VerbRun.Blocked, $"{refusal}: pass --data-dir"));
        var env = hub.Service.Environment;
        var journal = SettingLines.ValueOf(env, "HookPerf__Journal") is { Length: > 0 } file ? Path.GetDirectoryName(file) : null;
        var options = new UninstallOptions(o.Account, o.DataDir ?? hub.DataDir, context.Defaults.DataDir,
            o.QueueDir ?? SettingLines.ValueOf(env, "Hub__QueueDir") ?? context.Defaults.QueueDir,
            o.HookJournalDir ?? journal ?? context.Defaults.HookJournalDir, o.RemoveAccount, o.RemoveData, o.KeepFlipGrants, o.Apply);
        return HubUninstall.RunAsync(new GrantGuard(machine, context.Places), InstallContext.Commands, hub.Ask(machine), options, ct);
    }

    public static Task<VerbRun> RestartAsync(InstallContext context, InstallOptions o, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(o);
        return HubRestart.RunAsync(context.Machine, InstallContext.Commands, new RestartOptions(o.WipeData, o.ConfirmWipeData, o.NoBackup, o.Aghub), ct);
    }
}
