using System.Globalization;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Settings;
using GrantsPlan = AgentsHub.Install.Grants.GrantPlan;

namespace AgentsHub.Install.Plan;

/// <summary>
///     The plan's grant seam over <see cref="GrantPlanner" />. The install plan prints each memory root's own line and its
///     no-Org and refused-root blocks itself, so those are left out here.
/// </summary>
/// <remarks>Pattern: Adapter.</remarks>
/// <param name="machine">Read by the option refusals; a plan request carries its own.</param>
/// <param name="places">The protected directories and profile roots every grant is judged against.</param>
/// <param name="gitContainerSid">git's AppContainer SID (<see cref="RepoGrants.ContainerName" />).</param>
/// <param name="accountGroups">The hub account's groups, whose entries count as its own read.</param>
public sealed class GrantPlannerAdapter(
    InstallMachine machine,
    GrantPlaces places,
    string gitContainerSid,
    IReadOnlyList<string> accountGroups) : IGrantPlanner
{
    private const string LinkLinePrefix = "  link";
    private const string RootLinePrefix = "memory root ";

    public string? Refusal(ResolvedOptions options, CommandNames commands)
    {
        ArgumentNullException.ThrowIfNull(options);
        var grantOptions = Options(options, [], GrantPlanRequest.PlaceholderSid, commands);
        return GrantPlanner.OptionRefusals(grantOptions, new GrantGuard(machine, places)).FirstOrDefault();
    }

    public GrantPlan Plan(GrantPlanRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var guard = new GrantGuard(request.Machine, places);
        var plan = GrantPlanner.Plan(Options(request.Options, request.Roots, request.AccountSid, request.Commands), guard);
        var roots = request.Roots.Select(r => RootState(plan, r)).ToList();
        var rights = plan.Lines.Where(l => string.Equals(l.Step, PlanLine.Rights, StringComparison.Ordinal))
            .Select(l => l.Text).ToList();
        return new GrantPlan(
            roots,
            [.. rights.Where(IsRepositoryLine)],
            plan.AgentUsage?.Readable == true,
            [.. rights.Where(l => !IsRepositoryLine(l))],
            [.. plan.MemoryRoots.SelectMany(GrantLines.MemoryRoot)],
            plan.MemoryRoots.Any(e => e.Action == GrantAction.Grant),
            Blocked(plan, request.Roots, roots, guard));
    }

    private GrantOptions Options(ResolvedOptions o, IReadOnlyList<MemoryRootSetting> roots, string accountSid, CommandNames commands)
    {
        return GrantOptionsFor(o, roots, accountSid, accountGroups, gitContainerSid, commands);
    }

    /// <summary>Also used by the first install's and the upgrade's grant steps.</summary>
    public static GrantOptions GrantOptionsFor(ResolvedOptions o, IReadOnlyList<MemoryRootSetting> roots, string accountSid,
        IReadOnlyList<string> accountGroups, string gitContainerSid, CommandNames commands)
    {
        return new GrantOptions(o.DataDir, NullIfEmpty(o.BackupDir), NullIfEmpty(o.QueueDir), NullIfEmpty(o.HookJournalDir),
            [.. roots.Select(r => new MemoryRoot(r.Index, r.Path, r.Org, r.RepoPath))], accountSid, accountGroups,
            NullIfEmpty(o.OwnerSid), NullIfEmpty(o.GitPath), gitContainerSid, commands, NullIfEmpty(o.AgentUsageSnapshot),
            NullIfEmpty(o.AgentUsageTask), NullIfEmpty(o.EcoFlagPath),
            // an account not made yet means a first install, whose publish makes bin before the grants
            string.Equals(accountSid, GrantPlanRequest.PlaceholderSid, StringComparison.Ordinal));
    }

    /// <summary>The root's directory entry, matched by its reason text, and the link lines under it.</summary>
    private static RootReadState RootState(GrantsPlan plan, MemoryRootSetting root)
    {
        var entry = plan.MemoryRoots.FirstOrDefault(e =>
            string.Equals(e.Kind, PlannedGrant.DirectoryKind, StringComparison.Ordinal) &&
            e.Why.StartsWith(string.Create(CultureInfo.InvariantCulture, $"{RootLinePrefix}{root.Index} "), StringComparison.Ordinal));
        return new RootReadState(root.Index, entry is { Readable: true },
            entry is { Action: GrantAction.Skip } ? entry.Reason : null, LinkLines(plan, root.Index));
    }

    /// <summary>The preflight's link lines between this root's line and the next root's.</summary>
    private static List<string> LinkLines(GrantsPlan plan, int index)
    {
        var head = string.Create(CultureInfo.InvariantCulture, $"{RootLinePrefix}{index}:");
        var lines = new List<string>();
        var inRoot = false;
        foreach (var text in plan.Lines.Where(l => string.Equals(l.Step, PlanLine.Preflight, StringComparison.Ordinal)).Select(l => l.Text))
        {
            if (text.StartsWith(RootLinePrefix, StringComparison.Ordinal))
                inRoot = text.StartsWith(head, StringComparison.Ordinal);
            else if (inRoot && text.StartsWith(LinkLinePrefix, StringComparison.Ordinal))
                lines.Add(text.TrimStart());
        }

        return lines;
    }

    /// <summary>Drops the per-root lines the install plan's preflight adds itself.</summary>
    private static List<string> Blocked(GrantsPlan plan, IReadOnlyList<MemoryRootSetting> roots, List<RootReadState> states,
        GrantGuard guard)
    {
        var own = new List<string>();
        foreach (var root in roots)
        {
            if (string.IsNullOrEmpty(root.Org))
                own.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{RootLinePrefix}{root.Index} has no Org: the hub refuses to start with Memory on"));
            var refusal = states.First(s => s.Index == root.Index).Refusal;
            if (refusal is not null && root.Path is not null && guard.IsDirectory(root.Path))
                own.Add(string.Create(CultureInfo.InvariantCulture, $"{RootLinePrefix}{root.Index} {root.Path}: {refusal}"));
        }

        var blocked = plan.Blocked.ToList();
        foreach (var line in own)
            blocked.Remove(line);
        return blocked;
    }

    private static bool IsRepositoryLine(string line)
    {
        return line.StartsWith("repository:", StringComparison.Ordinal) || line.StartsWith("git:", StringComparison.Ordinal);
    }

    private static string? NullIfEmpty(string value)
    {
        return value.Length == 0 ? null : value;
    }
}
