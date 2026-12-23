namespace AgentsHub.Install.Grants;

/// <summary>
///     Plans every grant of a run without changing anything (the dry run and the preflight call it), and applies a plan
///     that blocks nothing in this order: memory roots, agent usage, eco folder, owner bin, repositories.
/// </summary>
public static class GrantPlanner
{
    private const string GitPathOption = "GitPath";

    public static GrantPlan Plan(GrantOptions options, GrantGuard guard)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(guard);
        if (OptionRefusals(options, guard) is { Count: > 0 } refused)
            return new GrantPlan([], [], null, null, null, [], [], [], [], refused);
        var log = InstallLog.Read(guard.Machine.Files, options.LogPath);
        var lines = new List<PlanLine>();
        var blocked = new List<string>();
        var roots = MemoryRootGrants.Plan(guard, options.Roots, options.AccountSid, options.AccountSids);
        RootPreflight(guard, options, roots, lines, blocked);
        var repos = Repositories(guard, options, log, lines, blocked);
        var usage = AgentUsage(guard, options, log, lines, blocked);
        if (options.HookJournalDir is { } journal)
            lines.Add(new PlanLine(PlanLine.Rights, GrantLines.HookJournal(journal, options.AccountSid)));
        var eco = options.EcoFlagPath is null ? null : EcoFolderGrant.Plan(guard, options.EcoFlagPath, options.OwnerSid ?? "", options.AccountSid, options.HubDirs());
        lines.Add(new PlanLine(PlanLine.Rights, GrantLines.Eco(eco, options.Names)));
        if (eco is { Blocks: true })
            blocked.Add($"eco flag {options.EcoFlagPath}: {eco.Reason}");
        var closed = OwnerBinGrant.ClosedToOwner(options.DataDir, options.BackupDir, options.QueueDir);
        var afterPublish = options.BinMadeByRun && guard.Machine.Files.Stat(Path.Combine(GrantPaths.Full(options.DataDir), "bin")) is null;
        var bin = afterPublish
            ? OwnerBinGrant.PlanAfterPublish(options.DataDir, options.OwnerSid, closed)
            : OwnerBinGrant.Plan(guard, options.DataDir, options.OwnerSid, closed);
        lines.Add(new PlanLine(PlanLine.Rights, afterPublish ? GrantLines.OwnerBinAfterPublish(bin) : GrantLines.OwnerBin(bin)));
        if (bin.Blocks)
            blocked.Add($"the owner's grant on {bin.Path}: {bin.Reason}");
        List<PlanLine> rootLines =
        [
            .. roots.SelectMany(GrantLines.MemoryRoot).Concat(GrantLines.MemoryRootsTail(roots, options.LogPath, options.Names))
                .Select(l => new PlanLine(PlanLine.Rights, l)),
        ];
        return new GrantPlan(roots, repos, usage, eco, bin, [.. log.Rows.Where(AgentUsageGrant.StaleFilter(options.AgentUsageSnapshot))],
            [.. log.Rows.Where(RepoGrants.StaleFilter(options.Roots, options.GitPath))], lines, rootLines, blocked);
    }

    /// <summary>Applies the plan; a blocked plan changes nothing. Stops at the first section that fails.</summary>
    public static GrantRun Apply(GrantPlan plan, GrantOptions options, GrantGuard guard)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(guard);
        if (plan.IsBlocked || plan.OwnerBin is null)
            return new GrantRun([], "the plan is blocked: nothing was changed");
        var log = InstallLog.Read(guard.Machine.Files, options.LogPath);
        List<string> lines = [];
        foreach (var step in Steps(plan, options, guard, log))
        {
            var run = step();
            lines.AddRange(run.Lines);
            if (run.Failed)
                return new GrantRun(lines, run.Failure);
        }

        return new GrantRun(lines, lines.Exists(l => l.Contains("REMAINS", StringComparison.Ordinal)) ? "a grant remains" : null);
    }

    private static IEnumerable<Func<GrantRun>> Steps(GrantPlan plan, GrantOptions options, GrantGuard guard, InstallLog log)
    {
        var sids = options.AccountSids;
        yield return () => GrantApplier.Apply(guard, log, plan.MemoryRoots, sids);
        var staleUsage = AgentUsageGrant.StaleFilter(options.AgentUsageSnapshot);
        yield return () => Prefixed("agent usage: ", GrantRemover.Remove(guard, log, staleUsage, true));
        if (plan.AgentUsage is { } usage)
            yield return () => GrantApplier.Apply(guard, log, [usage], sids);
        if (plan.Eco is { } eco)
            yield return () => EcoFolderGrant.Apply(guard, log, eco, options.OwnerSid ?? "", options.AccountSid, sids);
        yield return () => GrantApplier.Apply(guard, log, [plan.OwnerBin!], [options.OwnerSid ?? ""]); // Apply refused a plan without it
        var staleRepo = RepoGrants.StaleFilter(options.Roots, options.GitPath);
        yield return () => Prefixed("git: ", GrantRemover.Remove(guard, log, staleRepo, true));
        yield return () => RepoGrants.Apply(guard, log, plan.Repositories, sids, options.GitContainerSid);
    }

    // a removal that leaves a row goes on with the grants: its REMAINS line fails the run at the end
    private static GrantRun Prefixed(string prefix, GrantRun run)
    {
        return new GrantRun([.. run.Lines.Select(l => prefix + l)], null);
    }

    /// <summary>The option refusals (eco flag, agent usage, hook journal, git path) in the order they are checked.</summary>
    internal static List<string> OptionRefusals(GrantOptions options, GrantGuard guard)
    {
        var n = options.Names;
        List<string> refused = [];
        if (options.EcoFlagPath is { } eco && EcoFolderGrant.Refusal(guard, eco, options.HubDirs()) is { } ecoRefusal)
            refused.Add($"{n.Flag("EcoFlagPath")} {eco}: {ecoRefusal}");
        if (AgentUsageGrant.Refusal(guard, options.AgentUsageSnapshot, options.AgentUsageTask, options.HubDirs(), n) is { } usage)
            refused.Add($"{n.Flag("AgentUsageSnapshot")} {options.AgentUsageSnapshot}: {usage}");
        if (options.HookJournalDir is { } journal &&
            HookJournalGrant.Refusal(guard, journal, [.. new[] { options.DataDir, options.BackupDir, options.QueueDir }.OfType<string>()]) is { } hook)
            refused.Add($"{n.Flag("HookJournalDir")} {journal}: {hook}");
        if (GitPathCheck.Refusal(guard, options.GitPath) is { } git)
            refused.Add($"{n.Flag(GitPathOption)} {options.GitPath}: {git}");
        return refused;
    }

    private static void RootPreflight(GrantGuard guard, GrantOptions options, IReadOnlyList<PlannedGrant> plan, List<PlanLine> lines, List<string> blocked)
    {
        if (options.Roots.Count == 0)
            lines.Add(new PlanLine(PlanLine.Preflight, "memory roots: none configured"));
        foreach (var root in options.Roots)
            RootPreflight(guard, options, root, plan, lines, blocked);
        blocked.AddRange(plan.Where(e => e.Blocks).Select(e => $"{e.Why} -> {e.Path}: {e.Reason}"));
    }

    private static void RootPreflight(GrantGuard guard, GrantOptions options, MemoryRoot root, IReadOnlyList<PlannedGrant> plan,
        List<PlanLine> lines, List<string> blocked)
    {
        var kind = string.Equals(root.Org, "personal", StringComparison.OrdinalIgnoreCase) ? "personal" : $"work ({root.Org})";
        var entry = plan.FirstOrDefault(e => string.Equals(e.Kind, PlannedGrant.DirectoryKind, StringComparison.Ordinal) &&
                                             e.Why.StartsWith($"memory root {root.Index} ", StringComparison.Ordinal));
        var there = root.Path is not null && guard.IsDirectory(root.Path);
        lines.Add(new PlanLine(PlanLine.Preflight,
            $"memory root {root.Index}: {root.Path} | {kind} | {(there ? "exists" : "DOES NOT EXIST")} | readable by the hub account today: {YesNo(entry is { Readable: true })}"));
        if (string.IsNullOrEmpty(root.Org))
            blocked.Add($"memory root {root.Index} has no Org: the hub refuses to start with Memory on");
        if (entry is { Action: GrantAction.Skip } && there)
            blocked.Add($"memory root {root.Index} {root.Path}: {entry.Reason}");
        var linkOf = $"in memory root {root.Index}";
        lines.AddRange(plan.Where(e => e.Why.StartsWith("link", StringComparison.Ordinal) &&
                                       (e.Why.Contains(linkOf + ":", StringComparison.Ordinal) || e.Why.EndsWith(linkOf, StringComparison.Ordinal)))
            .Select(link => new PlanLine(PlanLine.Preflight, $"  {link.Why} -> {link.Path} | readable today: {YesNo(link.Readable)} | {link.Reason}")));
        if (root.RepoPath is not null)
            lines.Add(new PlanLine(PlanLine.Preflight,
                $"  repository {root.RepoPath}: {(options.GitPath is null ? $"no {options.Names.Flag(GitPathOption)}: not granted (git's checks answer 'unknown')" : $"granted with {options.Names.Flag(GitPathOption)} (below)")}"));
    }

    private static string YesNo(bool value)
    {
        return value ? "yes" : "no";
    }

    private static IReadOnlyList<PlannedGrant> Repositories(GrantGuard guard, GrantOptions options, InstallLog log, List<PlanLine> lines, List<string> blocked)
    {
        var plan = RepoGrants.Plan(guard, options.Roots, options.GitPath, options.AccountSid, options.AccountSids, options.GitContainerSid);
        lines.Add(new PlanLine(PlanLine.Preflight, options.GitPath is null
            ? $"git: none ({options.Names.Flag(GitPathOption)}): git's checks answer 'unknown'"
            : $"git: {options.GitPath} (only SYSTEM, Administrators and TrustedInstaller may change it and the directories above it)"));
        if (options.GitPath is null)
            lines.Add(new PlanLine(PlanLine.Rights, $"git: no git path configured ({options.Names.Flag(GitPathOption)}): no repository grant; git's checks answer 'unknown'"));
        lines.AddRange(plan.Select(e => new PlanLine(PlanLine.Rights, GrantLines.Repository(e))));
        var stale = GrantRemover.Remove(guard, log, RepoGrants.StaleFilter(options.Roots, options.GitPath), false);
        lines.AddRange(stale.Lines.Select(l => new PlanLine(PlanLine.Rights,
            $"git: {l}   # a repository no longer configured, or {options.Names.Flag(GitPathOption)} '': removed before the grants")));
        blocked.AddRange(plan.Where(e => e.Blocks).Select(e => $"{e.Why} -> {e.Path}: {e.Reason}"));
        return plan;
    }

    private static PlannedGrant? AgentUsage(GrantGuard guard, GrantOptions options, InstallLog log, List<PlanLine> lines, List<string> blocked)
    {
        var snapshot = options.AgentUsageSnapshot;
        var plan = snapshot is null ? null : AgentUsageGrant.Plan(guard, snapshot, options.AccountSid, options.AccountSids);
        if (snapshot is null)
        {
            lines.Add(new PlanLine(PlanLine.Preflight,
                $"agent usage: not configured - the site does not show the Agents page (pass {options.Names.Flag("AgentUsageSnapshot")} <the owner's snapshot> once the export task is registered)"));
        }
        else
        {
            var dir = Path.GetDirectoryName(snapshot) ?? snapshot;
            lines.Add(new PlanLine(PlanLine.Preflight,
                $"agent usage: snapshot {snapshot}, written by the owner's task {options.AgentUsageTask} | its directory {(guard.IsDirectory(dir) ? "exists" : "DOES NOT EXIST")} | readable by the hub account today: {(plan is { Readable: true } ? "yes" : "no")}"));
            if (plan is { Blocks: true })
                blocked.Add($"agent usage snapshot {snapshot}: {plan.Reason}" + (plan.Reason?.Contains("does not exist", StringComparison.Ordinal) == true
                    ? $" - {AgentUsageGrant.RunTaskFirst(options.AgentUsageTask, options.Names)}"
                    : ""));
        }

        lines.Add(new PlanLine(PlanLine.Rights, GrantLines.AgentUsage(plan, options.Names)));
        var stale = GrantRemover.Remove(guard, log, AgentUsageGrant.StaleFilter(snapshot), false);
        lines.AddRange(stale.Lines.Select(l => new PlanLine(PlanLine.Rights,
            $"agent usage: {l}   # another snapshot's directory ({options.Names.Flag("AgentUsageSnapshot")} changed): removed before the grants, as the uninstall removes it")));
        return plan;
    }
}
