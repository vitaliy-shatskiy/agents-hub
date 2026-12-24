using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Schema;
using AgentsHub.Install.Settings;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     The applied upgrade. Without a verified backup nothing is published, granted, stopped or replaced. A run that finds
///     a cut swap, or a committed one left closed, only repairs it and ends (exit 1): what it read at its start may
///     describe a build that was never verified or opened.
/// </summary>
public static class HubUpgrade
{
    public static async Task<UpgradeResult> RunAsync(InstallPlan plan, InstallMachine machine, UpgradeSeams seams,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(seams);
        List<string> lines = [];
        var service = RegisteredService.Read(machine);
        if (service.Facts is not { } facts)
            return new UpgradeResult(1, "no service is installed: nothing to upgrade", lines);
        // the registration as found: the previous version of the swap, and the restore guard's start reading
        var previous = new HubRegistration(facts.ImagePath, service.Environment, Path.GetDirectoryName(facts.ImagePath));
        var o = plan.Options;
        var account = machine.Accounts.Find(o.Account.Replace(@".\", "", StringComparison.Ordinal));
        if (account is null)
            return new UpgradeResult(1, $"the account {o.Account} does not exist: nothing was changed", lines);
        var context = new SwapContext(machine, o.BinRoot, o.DataDir,
            SettingLines.ValueOf(service.Environment, "Hub__DataPath") ?? Path.Join(o.DataDir, "data", "hub.db"),
            SettingLines.ValueOf(service.Environment, "Hub__PipeName") ?? HubLines.PipeName, account.Sid, seams.Data, seams.Reads,
            new UpgradeChecks(null, seams.Steps), seams.Commands);

        var repair = await SwapRepair.RunAsync(context, previous, ct).ConfigureAwait(false);
        if (repair is not null)
        {
            lines.AddRange(repair.Lines.Select(l => "repair: " + l));
            if (repair.Serving is not Serving.Finished)
                return await RepairEndAsync(context, seams.Steps, repair, lines, ct).ConfigureAwait(false);
        }

        var backupDir = SettingLines.ValueOf(service.Environment, "Hub__BackupDir") is { Length: > 0 } registered
            ? registered
            : o.BackupDir;
        var before = await BackupAsync(context, previous, backupDir, lines, ct).ConfigureAwait(false);
        if (before is null)
        {
            lines.Add("no verified backup: nothing was published, granted, stopped or replaced");
            return new UpgradeResult(1, "the service runs the installed version, untouched", lines);
        }

        return await PublishAndSwapAsync(context, plan, seams.Steps, previous, before.Value, lines, ct).ConfigureAwait(false);
    }

    private static async Task<UpgradeResult> PublishAndSwapAsync(SwapContext context, InstallPlan plan, IUpgradeSteps steps,
        HubRegistration previous, (string Copy, SchemaSnapshot Schema) before, List<string> lines, CancellationToken ct)
    {
        var published = await steps.PublishAsync(ct).ConfigureAwait(false);
        lines.AddRange(published.Lines);
        if (published.Next is not { } next)
        {
            lines.Add($"publish: {published.Failure}");
            return new UpgradeResult(1, "the service runs the installed version, untouched; no binary was replaced", lines);
        }

        if (await PreflightAsync(context, next, before.Copy, lines, ct).ConfigureAwait(false) is not { } expected)
            return new UpgradeResult(1, "the service runs the installed version, untouched; the new build's migration did not verify on a copy",
                lines);
        if (await GrantsFailureAsync(context, plan, steps, lines, ct).ConfigureAwait(false) is { } refused)
        {
            lines.Add("grants: " + refused);
            return new UpgradeResult(1, "the service runs the installed version, untouched; the grants made so far are in the install log",
                lines);
        }

        var health = new HubHealth(context, plan.Options.BackupDir, before.Copy, before.Schema, expected, plan.Options.Given.AllowSchemaChange);
        var swap = await HubSwap.RunAsync(context with { Checks = new UpgradeChecks(health, steps) }, previous, next, ct)
            .ConfigureAwait(false);
        lines.AddRange(swap.Lines.Select(l => "swap: " + l));
        return swap.Outcome switch
        {
            SwapOutcome.Committed => await AfterOpenAsync(steps, next, lines, ct).ConfigureAwait(false),
            SwapOutcome.Unopened => new UpgradeResult(1, "the new version is committed and verified, NOT open to the agents: see the swap lines", lines),
            SwapOutcome.RolledBack => new UpgradeResult(1,
                $"the service runs the previous version {previous.BinPath}; its binaries and the new ones are both on disk", lines),
            _ => new UpgradeResult(1,
                $"the service is NOT verified (running: {swap.Running}); the previous binaries are on disk, the journal is kept for the next run", lines),
        };
    }

    /// <summary>Null when the migration did not verify on a copy.</summary>
    private static async Task<SchemaSnapshot?> PreflightAsync(SwapContext context, HubRegistration next, string copy, List<string> lines,
        CancellationToken ct)
    {
        try
        {
            var preflight = await HubPreflight.RunAsync(context, next.BinPath, copy, HubSwitches.Enabled(next.Environment), ct)
                .ConfigureAwait(false);
            lines.AddRange(preflight.Lines);
            return preflight.Expected;
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            lines.AddRange(e.GetBaseException().Message.Split('\n').Where(l => l.Trim().Length > 0)
                .Select(l => l.StartsWith("preflight: ", StringComparison.Ordinal) ? l : "preflight: " + l));
            return null;
        }
    }

    /// <summary>Why the grants failed; null when they did not.</summary>
    private static async Task<string?> GrantsFailureAsync(SwapContext context, InstallPlan plan, IUpgradeSteps steps, List<string> lines,
        CancellationToken ct)
    {
        StepResult grants;
        try
        {
            grants = await steps.GrantsAsync(InstallLog.Read(context.Machine.Files, plan.Options.InstallLog), ct).ConfigureAwait(false);
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            grants = new StepResult([], StepFailure.Message(e));
        }

        lines.AddRange(grants.Lines.Select(l => "grants: " + l));
        return grants.Failure;
    }

    /// <summary>Null when there is no verified copy.</summary>
    private static async Task<(string Copy, SchemaSnapshot Schema)?> BackupAsync(SwapContext context, HubRegistration live,
        string backupDir, List<string> lines, CancellationToken ct)
    {
        try
        {
            var copy = await VerifiedBackup.TakeAsync(context.Machine, context.BinDir, live.Dir ?? "", backupDir, context.PipeName, ct)
                .ConfigureAwait(false);
            var schema = context.Data.Schema(copy);
            lines.Add($"backup: verified copy {copy}");
            lines.Add(
                @"backup: a swap that fails before its commit puts back the stopped snapshot (<DataDir>\preswap\<id>), not this copy; this copy is restored by hand only: docs\operations.md, Restore");
            return (copy, schema);
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            lines.Add("backup: " + StepFailure.Message(e));
            return null;
        }
    }

    /// <summary>
    ///     The site exists only once the published registration runs, so it is probed after the commit: a failure rolls nothing
    ///     back.
    /// </summary>
    private static async Task<UpgradeResult> AfterOpenAsync(IUpgradeSteps steps, HubRegistration next, List<string> lines,
        CancellationToken ct)
    {
        var site = await SiteAsync(steps, next, lines, ct).ConfigureAwait(false);
        var git = await steps.GitAsync(next, ct).ConfigureAwait(false);
        if (git is not null)
            lines.AddRange(git.Lines);
        if (site is not null)
            return new UpgradeResult(1, $"the service runs {next.BinPath} and serves the agents; {site} - next: the site line's step (free the port, then restart)", lines);
        if (git?.Failure is { } gitFailure)
            return new UpgradeResult(1, $"the service runs {next.BinPath} and serves the agents; {gitFailure} - next: the git line's reason (docs\\operations.md, Git)", lines);
        return new UpgradeResult(0, $"the service runs {next.BinPath}", lines);
    }

    /// <summary>Null when the site answers.</summary>
    private static async Task<string?> SiteAsync(IUpgradeSteps steps, HubRegistration next, List<string> lines, CancellationToken ct)
    {
        var site = await steps.SiteAsync(next, ct).ConfigureAwait(false);
        lines.AddRange(site.Lines.Select(l => "site: " + l));
        if (site.Failure is null)
            return null;
        lines.Add(
            $"site: FAILED {site.Failure} - the probe runs after the commit: the new version is committed and open to the agents, nothing is rolled back and no data restored. A taken port starts the hub without the site and logs an Error naming the port (Application event log, source {RegisteredService.EventSource}): free it, then restart");
        return "the site does not answer";
    }

    private static async Task<UpgradeResult> RepairEndAsync(SwapContext context, IUpgradeSteps steps, SwapResult repair,
        List<string> lines, CancellationToken ct)
    {
        var again = $"run {context.ApplyCommand} again to upgrade";
        switch (repair.Serving)
        {
            case Serving.Previous:
                return new UpgradeResult(1,
                    $"repair only: the swap an earlier run left was undone and the last verified version serves again; nothing else was done - {again}", lines);
            case Serving.Opened when repair.Next is { } opened:
                // the open starts the site too: probed as after a committed swap, never rolled back
                var site = await SiteAsync(steps, opened, lines, ct).ConfigureAwait(false);
                return new UpgradeResult(1, site is null
                    ? $"repair only: the committed version an earlier run left closed is now open to the agents; nothing else was done - {again}"
                    : $"repair only: the committed version an earlier run left closed is now open to the agents, but {site} - next: the site line's step, then {context.ApplyCommand} to upgrade", lines);
            case Serving.Blocked:
                return new UpgradeResult(1, "nothing was done: the registration is swap-private with no journal (see the repair line)", lines);
            default:
                return new UpgradeResult(1, "a run cut in the swap could not be repaired; nothing else was done", lines);
        }
    }
}
