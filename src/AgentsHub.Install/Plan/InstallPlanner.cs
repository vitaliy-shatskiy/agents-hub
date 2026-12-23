using System.Text;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Settings;

namespace AgentsHub.Install.Plan;

/// <summary>Plans an <c>aghub install</c> run: reads the machine through the port and the seams only, never writes.</summary>
public static class InstallPlanner
{
    public static PlanOutcome Plan(PlanInputs inputs, InstallMachine machine, PlanSeams seams)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(seams);
        var text = new PlanText();
        var service = RegisteredService.Read(machine);
        if (!OptionResolver.TryResolve(inputs, service.Environment, text, out var options, out var stop))
            return stop;
        IReadOnlyList<string>? configLines = null;
        if (inputs.Options.ConfigFile is { } file)
        {
            var read = ConfigFile.Convert(file, Encoding.UTF8.GetString(machine.Files.Read(file)));
            if (read is ConfigLinesRefused refused)
                return text.Failed("settings", refused.Reason);
            configLines = ((ConfigLinesRead)read).Lines;
        }

        var hubLines = HubLines.Build(new HubLineValues(options.DataDir, options.QueueDir, options.HookJournalDir,
            options.BackupDir, options.OwnerSid, options.EcoFlagPath, options.AgentUsageSnapshot, options.AgentUsageTask,
            options.GitPath));
        var newSettings = SettingsMerge.Merge(service.Environment, hubLines, configLines, options.Enable, options.Disable);
        if (seams.Grants.Refusal(options, inputs.Commands) is { } refusal)
            return text.BlockedAtOnce(refusal);
        var run = new PlanRun(inputs, options, service.Environment, newSettings, machine, seams, text);
        return service.Facts is null ? new FirstInstallDryRun(run).Plan() : Upgrade(run, service);
    }

    private static PlanOutcome Upgrade(PlanRun run, RegisteredService service)
    {
        var facts = new UpgradePreflight(run, service).Run();
        if (facts.Blocked.Count > 0)
            return run.Text.Blocked(facts.Blocked);
        var preflightLines = run.Text.Lines.Count;
        if (!run.Options.Given.Apply)
            new UpgradeDryRun(run, facts).Print();
        return new Planned([.. run.Text.Lines],
            new InstallPlan(run.Options, facts.Mode, run.Existing, run.NewSettings, facts.Grants, preflightLines));
    }
}
