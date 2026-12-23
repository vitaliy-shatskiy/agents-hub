using AgentsHub.Install.Settings;

namespace AgentsHub.Install.Plan;

/// <summary>The preflight's lines around the grant plan, and their blocked lines in plan order.</summary>
internal sealed class GrantPreflight(PlanRun run, List<string> blocked)
{
    private const string Step = PlanSteps.Preflight;
    private const string Rights = PlanSteps.Rights;

    private ResolvedOptions O => run.Options;

    private CommandNames C => run.Inputs.Commands;

    public void Print(GrantPlan grants)
    {
        var text = run.Text;
        var roots = SettingLines.MemoryRoots(run.NewSettings);
        if (roots.Count == 0)
            text.Say(Step, "memory roots: none configured" +
                           (O.Given.ConfigFile is null ? $" (pass {C.Flag("ConfigFile")} <json> with Memory.Roots)" : ""));
        foreach (var root in roots)
            Root(root, grants.Roots.FirstOrDefault(r => r.Index == root.Index));
        blocked.AddRange(grants.Blocked);
        text.Say(Step, O.GitPath.Length > 0
            ? $"git: {O.GitPath} (only SYSTEM, Administrators and TrustedInstaller may change it and the directories above it)"
            : $"git: none ({C.Flag("GitPath")}): git's checks answer 'unknown'");
        text.SayAll(Rights, grants.RepositoryLines);
        if (O.AgentUsageSnapshot.Length > 0)
        {
            var dir = Path.GetDirectoryName(O.AgentUsageSnapshot) ?? "";
            text.Say(Step,
                $"agent usage: snapshot {O.AgentUsageSnapshot}, written by the owner's task {O.AgentUsageTask} | its directory {(IsDirectory(dir) ? "exists" : "DOES NOT EXIST")} | readable by the hub account today: {YesNo(grants.AgentUsageReadable)}");
        }
        else
            text.Say(Step,
                $"agent usage: not configured - the site does not show the Agents page (pass {C.Flag("AgentUsageSnapshot")} <the owner's snapshot> once the export task is registered)");

        text.SayAll(Rights, grants.RightsLines);
        EnableMemory(roots, grants);
    }

    private void Root(MemoryRootSetting root, RootReadState? state)
    {
        var there = root.Path is not null && IsDirectory(root.Path);
        run.Text.Say(Step,
            $"memory root {root.Index}: {root.Path} | {root.Kind} | {(there ? "exists" : "DOES NOT EXIST")} | readable by the hub account today: {YesNo(state?.Readable == true)}");
        if (string.IsNullOrEmpty(root.Org))
            blocked.Add($"memory root {root.Index} has no Org: the hub refuses to start with Memory on");
        if (state?.Refusal is { } refusal && there)
            blocked.Add($"memory root {root.Index} {root.Path}: {refusal}");
        foreach (var link in state?.LinkLines ?? [])
            run.Text.Say(Step, "  " + link);
        if (root.RepoPath is not null)
            run.Text.Say(Step, $"  repository {root.RepoPath}: " + (O.GitPath.Length > 0
                ? $"granted with {C.Flag("GitPath")} (below)"
                : $"no {C.Flag("GitPath")}: not granted (git's checks answer 'unknown')"));
    }

    /// <summary>Turning Memory on needs a configured root and every root present and readable by the account.</summary>
    private void EnableMemory(IReadOnlyList<MemoryRootSetting> roots, GrantPlan grants)
    {
        if (!O.Enable.Contains("Memory", StringComparer.Ordinal))
            return;
        if (roots.Count == 0)
            blocked.Add($"{C.Flag("Enable")} Memory: no memory root is configured ({C.Flag("ConfigFile")})");
        foreach (var root in roots)
        {
            var state = grants.Roots.FirstOrDefault(r => r.Index == root.Index);
            if (state?.Readable != true)
                blocked.Add(
                    $"{C.Flag("Enable")} Memory: {root.Path} is not there or not readable by the hub account ({state?.Refusal ?? $"no grant yet: run the upgrade with {C.Apply} first"})");
        }
    }

    private bool IsDirectory(string path)
    {
        return run.Machine.Files.Stat(path) is { IsDirectory: true };
    }

    private static string YesNo(bool value)
    {
        return value ? "yes" : "no";
    }
}
