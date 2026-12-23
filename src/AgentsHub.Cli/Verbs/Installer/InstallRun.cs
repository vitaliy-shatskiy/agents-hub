using AgentsHub.Install;
using AgentsHub.Install.FirstInstall;
using AgentsHub.Install.Lock;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Publish;
using AgentsHub.Install.Retention;
using AgentsHub.Install.Upgrade;
using AgentsHub.Install.UpgradeFinish;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary>
///     <c>aghub install</c>: first install or upgrade, a dry run without <c>--apply</c>. An apply holds
///     <see cref="InstallContext.ApplyLock" /> throughout (held: exit 2) and first undoes a cut first install, whose
///     service the planner would otherwise take for an upgrade.
/// </summary>
public static class InstallRun
{
    public static async Task<VerbRun> RunAsync(InstallContext context, InstallOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(options);
        var machine = context.Machine;
        if (!options.Apply)
        {
            var commands = InstallContext.Commands;
            return FirstInstallJournal.Read(machine.Files, machine.AccessControl, context.FirstInstallJournal) is NoJournal
                ? await PlanAsync(context, options, ct).ConfigureAwait(false)
                : VerbRun.Block(VerbRun.Blocked,
                    $"a first install was cut and left its journal {context.FirstInstallJournal}: {commands.Install} {commands.Apply} undoes it first");
        }

        var locker = new InstallLock(machine);
        if (locker.Enter(context.ApplyLock) is LockHeld held)
            return VerbRun.Block(VerbRun.Blocked, held.Reason);
        try
        {
            if (await new FirstInstaller(machine).FinishCutRunAsync(context.FirstInstallJournal, context.Places, Scope(context, options))
                    .ConfigureAwait(false) is { } cut)
                return new VerbRun(cut.Exit, cut.Lines);
            return await PlanAsync(context, options, ct).ConfigureAwait(false);
        }
        finally
        {
            locker.Exit(context.ApplyLock);
        }
    }

    private static async Task<VerbRun> PlanAsync(InstallContext context, InstallOptions options, CancellationToken ct)
    {
        var machine = context.Machine;
        var commands = InstallContext.Commands;
        if ((options.Repo ?? CheckoutReader.Above(AppContext.BaseDirectory) ?? CheckoutReader.Above(context.Host.CurrentDirectory)) is not { } repo)
            return VerbRun.Block(VerbRun.Blocked, "no Agents Hub checkout above this aghub or the current directory: run it at the checkout or pass --repo <checkout>");
        var checkout = await CheckoutReader.ReadAsync(machine, repo, context.Env("PATH"), context.Env("PATHEXT"), ct).ConfigureAwait(false);
        var inputs = new PlanInputs(options with { Repo = repo }, context.Defaults, checkout, machine.Processes.Current().UserSid, commands);
        var reads = new SwapJournalReads();
        var seams = new PlanSeams(new GrantPlannerAdapter(machine, context.Places, context.GitContainerSid, InstallContext.AccountGroups),
            new RetentionPreview(new BinRetention(machine)), reads);
        var outcome = InstallPlanner.Plan(inputs, machine, seams);
        if (outcome is not Planned planned || !options.Apply)
            return new VerbRun(outcome.Exit, outcome.Lines);
        var preflight = planned.Lines.Take(planned.Plan.PreflightLines).ToList();
        var applied = planned.Plan.Mode == InstallMode.FirstInstall
            ? await FirstAsync(context, planned.Plan, ct).ConfigureAwait(false)
            : await UpgradeAsync(context, planned.Plan, reads, ct).ConfigureAwait(false);
        return applied with { Lines = [.. preflight, .. applied.Lines] };
    }

    private static async Task<VerbRun> FirstAsync(InstallContext context, InstallPlan plan, CancellationToken ct)
    {
        var machine = context.Machine;
        var tools = PublishTools.Find(context.Env("PATH"), context.Env("PATHEXT"));
        if (tools.Tools is not { } found)
            return new VerbRun(VerbRun.Remains, [$"FAILED step 'publish': {tools.Missing}"]);
        var request = new FirstInstallRequest(plan, context.FirstInstallJournal, found, context.VsInstallerDir, context.Env("PATH"), context.Places,
            context.GitContainerSid, InstallContext.AccountGroups, new HttpSiteProbe(machine.Time), new CliPathCheck(machine), InstallContext.Commands);
        var outcome = await new FirstInstaller(machine).RunAsync(request, ct).ConfigureAwait(false);
        return new VerbRun(outcome.Exit, outcome.Lines);
    }

    private static async Task<VerbRun> UpgradeAsync(InstallContext context, InstallPlan plan, SwapJournalReads reads, CancellationToken ct)
    {
        var machine = context.Machine;
        var lockPath = InstallLock.PathIn(plan.Options.DataDir);
        var locker = new InstallLock(machine);
        if (locker.Enter(lockPath) is LockHeld held)
            return VerbRun.Block(VerbRun.Blocked, held.Reason);
        try
        {
            var steps = new VerbUpgradeSteps(context, plan, PublishTools.Find(context.Env("PATH"), context.Env("PATHEXT")),
                new HttpSiteProbe(machine.Time), new CliPathCheck(machine));
            var upgrade = new UpgradeSeams(steps, new SqliteUpgradeDatabase(machine.Files), reads, InstallContext.Commands);
            var result = await UpgradeApply.RunAsync(plan, machine, UpgradeFinishSeams.Of(upgrade, context.Places, machine, plan.Options), ct)
                .ConfigureAwait(false);
            return result.Exit switch
            {
                0 => new VerbRun(0, [.. result.Lines, $"upgraded: {result.State}"]),
                VerbRun.Remains => new VerbRun(VerbRun.Remains, [.. result.Lines, $"FAILED: {result.State}"]),
                _ => new VerbRun(result.Exit, result.Lines),
            };
        }
        finally
        {
            locker.Exit(lockPath);
        }
    }

    private static FirstInstallScope Scope(InstallContext context, InstallOptions o)
    {
        var defaults = context.Defaults;
        var eco = o.EcoFlagPath is { Length: > 0 } flag ? Path.GetDirectoryName(flag) : null;
        string?[] dirs = [o.DataDir ?? defaults.DataDir, o.BackupDir, o.QueueDir ?? defaults.QueueDir, o.HookJournalDir ?? defaults.HookJournalDir, eco];
        return new FirstInstallScope(o.Account, [.. dirs.OfType<string>().Where(d => d.Length > 0)]);
    }

}
