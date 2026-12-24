using System.Globalization;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.PathEntry;
using AgentsHub.Install.Settings;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.Plan;

/// <summary>The plan of a first install (no service installed).</summary>
internal sealed class FirstInstallDryRun(PlanRun run)
{
    /// <summary>Marks an account as the hub's; one without it is never reused.</summary>
    public const string AccountDescription = "Agents Hub service account";

    private ResolvedOptions O => run.Options;

    private CommandNames C => run.Inputs.Commands;

    public PlanOutcome Plan()
    {
        var text = run.Text;
        if (O.SwitchesOnly)
            return text.BlockedAtOnce(
                $"service {RegisteredService.Name} is not installed: {C.Flag("Enable")} and {C.Flag("Disable")} change an installed hub");
        text.Say(PlanSteps.Preflight, $"service {RegisteredService.Name} is not installed: a first install of {O.Version} from {run.Inputs.Source.Name}");
        var existing = run.Machine.Accounts.Find(O.Account);
        if (existing is not null && AccountRefusal(existing) is { } refusal)
            return text.Failed("first install", refusal);
        if (!O.Given.NoPath && MachinePath.Refusal(CurrentLink.CliIn(O.BinRoot)) is { } unfit)
            return text.BlockedAtOnce($"{unfit}; choose another {C.Flag("DataDir")} or pass {C.Flag("NoPath")}");
        var usageDir = Path.GetDirectoryName(O.AgentUsageSnapshot) ?? "";
        if (O.AgentUsageSnapshot.Length > 0 && run.Machine.Files.Stat(usageDir) is not { IsDirectory: true })
            return text.BlockedAtOnce(
                $"the directory of {C.Flag("AgentUsageSnapshot")} {O.AgentUsageSnapshot} does not exist: {AgentUsageGrant.RunTaskFirst(O.AgentUsageTask, C)}");
        var grants = run.Seams.Grants.Plan(new GrantPlanRequest(O, SettingLines.MemoryRoots(run.NewSettings),
            GrantPlanRequest.PlaceholderSid, C, run.Machine));
        var preflightLines = text.Lines.Count;
        if (grants.Blocked.Count > 0)
            return text.Blocked(grants.Blocked);
        text.Say(PlanSteps.FirstInstall,
            $@"account .\{O.Account} ({(existing is null ? "created" : "exists: its password is reset")}), its logon rights");
        text.Say(PlanSteps.FirstInstall,
            $@"{O.DataDir} with data\, secrets\, bin\ closed to SYSTEM, Administrators and the account; backups in {O.BackupDir}; queue {O.QueueDir} (Modify for the account)");
        text.Say(PlanSteps.FirstInstall,
            $@"publish into {Path.Join(O.BinRoot, O.Version)}; event source {RegisteredService.EventSource}; service {RegisteredService.Name} (delayed automatic start); start; link bin\current");
        text.SayAll(PlanSteps.Rights, grants.RightsLines);
        text.SayAll(PlanSteps.Rights, grants.MemoryGrantLines);
        text.Say(PlanSteps.FirstInstall, string.Create(CultureInfo.InvariantCulture,
            $"{run.Inputs.Source.FirstSite}; site on 127.0.0.1:{HubLines.SitePort}, probed after the start"));
        text.Say(PlanSteps.FirstInstall, O.Given.NoPath
            ? $"the machine Path stays as it is ({C.Flag("NoPath")})"
            : $"{CurrentLink.CliIn(O.BinRoot)} at the end of the machine Path ({C.Flag("NoPath")} leaves Path as it is)");
        text.Say(PlanSteps.Config, $"settings: {string.Join(" | ", run.NewSettings)}");
        text.Plain($"dry run: nothing was changed. Apply: {C.Install} {C.Apply}");
        return new Planned([.. text.Lines],
            new InstallPlan(O, InstallMode.FirstInstall, run.Existing, run.NewSettings, grants, preflightLines));
    }

    /// <summary>An existing account is reused only when this installer made it: never the installing user, an administrator or a person's account.</summary>
    private string? AccountRefusal(LocalAccount account)
    {
        if (string.Equals(account.Sid, O.OwnerSid, StringComparison.OrdinalIgnoreCase))
            return $"account {account.Name} is the current user";
        if (!string.Equals(account.Description, AccountDescription, StringComparison.Ordinal))
            return
                $"account {account.Name} exists and is not a hub account (its description is not '{AccountDescription}'): choose another {C.Flag("Account")}";
        return account.InAdministrators ? $"account {account.Name} is a member of Administrators" : null;
    }
}
