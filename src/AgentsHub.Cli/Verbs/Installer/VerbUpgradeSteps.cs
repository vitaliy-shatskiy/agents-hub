using System.Globalization;
using AgentsHub.Install.FirstInstall;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Publish;
using AgentsHub.Install.Settings;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Cli.Verbs.Installer;

/// <summary>The upgrade's feature steps on this PC: publish, grants, site probe, git check, CLI path check.</summary>
public sealed class VerbUpgradeSteps(InstallContext context, InstallPlan plan, PublishToolsLookup tools, ISiteProbe site, ICliPathCheck cliPath)
    : IUpgradeSteps
{
    private ResolvedOptions O => plan.Options;

    public async Task<PublishStep> PublishAsync(CancellationToken ct)
    {
        if (tools.Tools is null && O.Package is null)
            return new PublishStep(null, [], tools.Missing);
        var machine = context.Machine;
        var stage = PublishStage.For(machine, Path.Join(O.BinRoot, O.Version));
        var request = new PublishRequest(O.Repo, stage, tools.Tools, context.VsInstallerDir,
            context.Env("PATH"), O.Package);
        return await new HubPublisher(machine).PublishAsync(request, ct).ConfigureAwait(false) switch
        {
            Published published => new PublishStep(new HubRegistration(Path.Join(published.Stage, "AgentsHub.Core.exe"), plan.NewSettings, published.Stage),
                [$"published {published.Stage}"]),
            PublishRefused refused => new PublishStep(null, [], refused.Reason),
            var other => throw new InvalidOperationException($"an unknown publish outcome {other}"),
        };
    }

    public Task<StepResult> GrantsAsync(InstallLog log, CancellationToken ct)
    {
        var account = context.Machine.Accounts.Find(O.Account.Replace(@".\", "", StringComparison.Ordinal));
        if (account is null)
            return Task.FromResult(new StepResult([], $"the account {O.Account} does not exist"));
        var options = GrantPlannerAdapter.GrantOptionsFor(O, SettingLines.MemoryRoots(plan.NewSettings), account.Sid, InstallContext.AccountGroups,
            context.GitContainerSid, InstallContext.Commands);
        var guard = new GrantGuard(context.Machine, context.Places);
        var planned = GrantPlanner.Plan(options, guard);
        if (planned.IsBlocked)
            return Task.FromResult(new StepResult([], $"the grants are not made: {string.Join("; ", planned.Blocked)}"));
        // the planner reads the install log at its own path again: the file the upgrade read under the lock
        var applied = GrantPlanner.Apply(planned, options, guard);
        return Task.FromResult(new StepResult(applied.Lines, applied.Failure));
    }

    public async Task<StepResult> SiteAsync(HubRegistration next, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(next);
        var probed = await site.ProbeAsync(next.Environment, ct).ConfigureAwait(false);
        return probed.Healthy ? new StepResult([probed.Line]) : new StepResult([], probed.Line);
    }

    /// <summary>With a git path and Memory on: the new build's CLI runs <c>aghub memory git</c> on the agents' pipe.</summary>
    public async Task<StepResult?> GitAsync(HubRegistration next, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (O.GitPath.Length == 0 || !HubSwitches.Enabled(next.Environment).Contains("Memory", StringComparer.OrdinalIgnoreCase) ||
            next.Dir is not { } dir)
            return null;
        var pipe = SettingLines.ValueOf(next.Environment, "Hub__PipeName") ?? HubLines.PipeName;
        string why;
        try
        {
            var run = await HubCli.RunAsync(context.Machine, O.BinRoot, Path.Join(dir, "cli", "aghub.exe"), ["memory", "git"],
                new Dictionary<string, string?>(StringComparer.Ordinal) { [HubClient.PipeVariable] = pipe }, O.BinRoot, null, ct).ConfigureAwait(false);
            var said = string.Join("; ", new[] { run.Output, run.Error }.SelectMany(t => t.Split('\n')).Select(l => l.Trim()).Where(l => l.Length > 0));
            if (run.ExitCode == 0)
                return new StepResult([$"git: OK - {said}"]);
            why = string.Create(CultureInfo.InvariantCulture, $"{said} (aghub memory git exited {run.ExitCode}{(run.ExitCode == 2 ? ": it did not run" : "")})");
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            // the new CLI may not run elevated (CliTrust) or did not start: the check did not run
            why = e.Message.Trim();
        }

        return new StepResult([$"git: FAILED {why} - the check runs after the commit: the new version is committed and open to the agents, " +
                               "nothing is rolled back; git's checks answer 'unknown' until it is fixed"], "git does not read the configured repositories");
    }

    public string? CliPathProblem(string versionDir)
    {
        return cliPath.Problem(O.BinRoot, versionDir);
    }
}
