using AgentsHub.Install.Grants;
using AgentsHub.Install.Plan;

namespace AgentsHub.Install.Tests.Fakes.Plan;

/// <summary>
///     The grant plan in the production line formats (<see cref="GrantLines" />): everything already granted unless
///     arranged otherwise. Records the requests it was given.
/// </summary>
internal sealed class FakeGrantPlanner : IGrantPlanner
{
    private const string AccountReads = "the hub account reads it already";

    private readonly List<GrantPlanRequest> _requests = [];

    /// <summary>Links inside a root, each covered by a root.</summary>
    public List<(int Root, string Name, string Target, string CoveringRoot)> Links { get; } = [];

    /// <summary>Roots the account cannot read today, with the grant's refusal (null: none).</summary>
    public Dictionary<int, string?> Unreadable { get; } = [];

    public string? OptionRefusal { get; set; }

    public List<string> Blocked { get; } = [];

    public IReadOnlyList<GrantPlanRequest> Requests => _requests;

    public string? Refusal(ResolvedOptions options, CommandNames commands)
    {
        return OptionRefusal;
    }

    public AgentsHub.Install.Plan.GrantPlan Plan(GrantPlanRequest request)
    {
        _requests.Add(request);
        var roots = request.Roots.Select(r => new RootReadState(r.Index, !Unreadable.ContainsKey(r.Index),
            Unreadable.GetValueOrDefault(r.Index),
            [.. Links.Where(l => l.Root == r.Index).Select(l =>
                $"{LinkWhy(l.Name, r.Index)} -> {l.Target} | readable today: yes | {Covered(l.CoveringRoot)}")]));
        return new AgentsHub.Install.Plan.GrantPlan([.. roots], RepositoryLines(request), true, RightsLines(request),
            MemoryGrantLines(request), false, [.. Blocked]);
    }

    private static PlannedGrant Present(string path, GrantSpec spec, string sid, string why, string reason, string? holder = null)
    {
        return new PlannedGrant(path, PlannedGrant.DirectoryKind, spec, sid, why, GrantAction.Present, reason, [], true, false,
            holder is null ? null : RepoGrants.Purpose, holder);
    }

    private static string LinkWhy(string name, int root)
    {
        return $"link {name} in memory root {root}: the import follows it (D100)";
    }

    private static string Covered(string root)
    {
        return $"inside the configured root {root}, whose grant reaches it";
    }

    private static List<string> RepositoryLines(GrantPlanRequest request)
    {
        return
        [
            .. request.Roots.Where(r => r.RepoPath is not null).SelectMany(r =>
            {
                var why = $"repository of memory root {r.Index} (Graph__GitPath)";
                return new[]
                {
                    GrantLines.Repository(Present(r.RepoPath!, GrantSpec.Tree, request.AccountSid, $"{why}: the hub reads the files facts cite",
                        AccountReads, RepoGrants.AccountHolder)),
                    GrantLines.Repository(Present(r.RepoPath + @"\.git", GrantSpec.TreeExecute, request.AccountSid,
                        $"{why}: git reads it in its container {RepoGrants.ContainerName}",
                        "git's container has read and execute by its own entry already", RepoGrants.ContainerHolder)),
                };
            }),
        ];
    }

    private static List<string> RightsLines(GrantPlanRequest request)
    {
        var o = request.Options;
        var lines = new List<string>();
        if (o.AgentUsageSnapshot.Length > 0)
            lines.Add(GrantLines.AgentUsage(Present(Path.GetDirectoryName(o.AgentUsageSnapshot)!, GrantSpec.Files, request.AccountSid,
                $"agent usage snapshot {Path.GetFileName(o.AgentUsageSnapshot)} (AgentUsage__Snapshot): the Agents page reads it; the files directly in the directory, not its subdirectories",
                AccountReads), request.Commands));
        lines.Add(GrantLines.HookJournal(o.HookJournalDir, request.AccountSid));
        if (o.EcoFlagPath.Length > 0)
            lines.Add(GrantLines.Eco(new EcoFolderPlan(Path.GetDirectoryName(o.EcoFlagPath), o.EcoFlagPath, EcoFolderAction.Present, null), request.Commands));
        lines.Add(GrantLines.OwnerBin(Present(o.BinRoot, GrantSpec.TreeExecute, o.OwnerSid,
            "D183: aghub runs from a non-elevated process of the owner (owner-only operations are still refused at the pipe)",
            "the owner's user has read and execute by his own entry already")));
        return lines;
    }

    private List<string> MemoryGrantLines(GrantPlanRequest request)
    {
        var lines = new List<string>();
        foreach (var root in request.Roots)
        {
            var kind = string.Equals(root.Kind, "personal", StringComparison.Ordinal) ? "personal" : $"work: {root.Org}";
            lines.AddRange(GrantLines.MemoryRoot(Present(root.Path!, GrantSpec.Tree, request.AccountSid,
                $"memory root {root.Index} ({kind}): the import reads it", AccountReads)));
            lines.AddRange(Links.Where(l => l.Root == root.Index).SelectMany(l => GrantLines.MemoryRoot(
                Present(l.Target, GrantSpec.Tree, request.AccountSid, LinkWhy(l.Name, root.Index), Covered(l.CoveringRoot)) with
                {
                    Action = GrantAction.Covered,
                })));
        }

        return lines;
    }
}
