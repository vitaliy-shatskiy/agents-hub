using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Retention;
using AgentsHub.Install.Settings;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.UpgradeFinish;

/// <summary>
///     The applied upgrade or switches-only run, once the lock is taken: preflight-verb probe, reclose inside the stopped
///     window, <see cref="HubUpgrade" />, then pruning and the embedding check after a verified upgrade only.
/// </summary>
public static class UpgradeApply
{
    public static async Task<UpgradeResult> RunAsync(InstallPlan plan, InstallMachine machine, UpgradeFinishSeams seams, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(seams);
        var o = plan.Options;
        var service = RegisteredService.Read(machine);
        var pipe = SettingLines.ValueOf(service.Environment, "Hub__PipeName") ?? HubLines.PipeName;
        var liveExe = service.Facts?.ImagePath;
        var liveDir = Path.GetDirectoryName(liveExe);
        List<string> lines = [];
        if (plan.Mode == InstallMode.SwitchesOnly && liveExe is not null)
        {
            var probe = await PreflightVerbProbe.ProbeAsync(machine, o.BinRoot, o.DataDir, liveExe, pipe, ct).ConfigureAwait(false);
            if (probe.Warning is { } left)
                lines.Add(left);
            if (probe.Problem is { } problem)
                return Blocked(seams.Upgrade.Commands, problem, lines);
        }

        if (plan.Mode == InstallMode.SwitchesOnly)
            lines.Add("preflight: the installed build answers the preflight verb");

        var installed = o.SwitchesOnly && liveDir is not null
            ? new HubRegistration(Path.Join(liveDir, "AgentsHub.Core.exe"), plan.NewSettings, liveDir)
            : null;
        var steps = new StageStepsDecorator(seams.Upgrade.Steps, installed);
        List<string> rights = [];
        var run = o.Given.RecloseDataDir && !o.SwitchesOnly
            ? machine with { Services = new RecloseOnStartDecorator(machine.Services, machine.Registry, () => steps.Next, () => Reclose(machine, o, seams, rights)) }
            : machine;
        var result = await HubUpgrade.RunAsync(plan, run, seams.Upgrade with { Steps = steps }, ct).ConfigureAwait(false);
        lines.AddRange(result.Lines);
        lines.AddRange(rights.Select(l => "rights: " + l));
        if (result.Exit != 0 || o.SwitchesOnly || steps.Next?.Dir is not { } stage || liveDir is null)
            return result with { Lines = lines };

        // only after a verified upgrade, never a failure: what is in use stays for a later run, the replaced version is the rollback
        lines.AddRange(new BinRetention(machine).AfterUpgrade(o.BinRoot, o.Version, stage, liveDir));
        if (!HubSwitches.Enabled(plan.NewSettings).Contains(HubSwitches.Search, StringComparer.Ordinal))
            return result with { Lines = lines }; // Search off: no embedding worker ever starts
        lines.Add(await EmbeddingCheck.RunAsync(machine, o.BinRoot, stage,
            SettingLines.ValueOf(plan.NewSettings, "Hub__PipeName") ?? pipe, ct).ConfigureAwait(false));
        return result with { Lines = lines };
    }

    private static UpgradeResult Blocked(CommandNames commands, string problem, IReadOnlyList<string> before)
    {
        return new UpgradeResult(2, "blocked: nothing was changed",
        [
            .. before,
            $"blocked: the installed build cannot preflight the migration ({problem}): upgrade first ({commands.Install} {commands.Apply}), then turn switches on",
            "blocked: nothing was changed",
        ]);
    }

    /// <summary>Closes the data directory again, then makes the owner's grant on bin again; null when both are done.</summary>
    private static string? Reclose(InstallMachine machine, ResolvedOptions o, UpgradeFinishSeams seams, List<string> lines)
    {
        var guard = new GrantGuard(machine, seams.Places);
        var log = InstallLog.Read(machine.Files, o.InstallLog);
        var closed = OwnerBinGrant.ClosedToOwner(o.DataDir, o.BackupDir, o.QueueDir);
        var run = OwnerBinGrant.Reclose(guard, log, () =>
        {
            if (seams.CloseDataDir() is { } refused)
                throw new InvalidOperationException($"the reclose of {o.DataDir} is not done: {refused}");
        }, o.DataDir, o.OwnerSid, closed);
        lines.AddRange(run.Lines);
        return run.Failure;
    }
}
