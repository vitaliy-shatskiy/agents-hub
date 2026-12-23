using AgentsHub.Install.Grants;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Settings;

namespace AgentsHub.Install.FirstInstall;

/// <summary>
///     The rights of the hub account, planned again now that the account exists. A blocked plan fails the step. The intent
///     records the log's rows before it, so the undo removes exactly the rows this run added.
/// </summary>
internal static class GrantStep
{
    public static FirstInstallStep Step { get; } = new("rights of the hub account (spec 4.8)", Probe, (run, _) => Task.FromResult(Apply(run)));

    /// <summary>Same path, SID and spec is the same grant.</summary>
    public static string RowKey(GrantRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return $"{row.Path}|{row.Sid}|{row.SpecText}";
    }

    private static IReadOnlyList<JournalObject> Probe(FirstInstallRun run)
    {
        var options = Options(run);
        var rows = InstallLog.Read(run.Machine.Files, options.LogPath).Rows.Select(RowKey).ToList();
        List<JournalObject> objects = [new(ObjectKinds.Grants, options.LogPath, true, run.AccountSid, rows)];
        if (options.EcoFlagPath is { } flag && Path.GetDirectoryName(flag) is { } folder)
            objects.Insert(0, run.Directory(folder));
        return objects;
    }

    private static string? Apply(FirstInstallRun run)
    {
        var options = Options(run);
        var guard = run.Guard;
        var plan = GrantPlanner.Plan(options, guard);
        if (plan.IsBlocked)
            return $"the grants are not made: {string.Join("; ", plan.Blocked)} (fix the config file and run again)";
        var applied = GrantPlanner.Apply(plan, options, guard);
        run.Lines.AddRange(applied.Lines.Select(l => $"[{PlanLine.Rights}] {l}"));
        return applied.Failure;
    }

    private static GrantOptions Options(FirstInstallRun run)
    {
        var r = run.Request;
        return GrantPlannerAdapter.GrantOptionsFor(run.Options, SettingLines.MemoryRoots(r.Plan.NewSettings), run.AccountSid,
            r.AccountGroups, r.GitContainerSid, r.Commands);
    }
}
