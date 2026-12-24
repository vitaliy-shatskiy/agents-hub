namespace AgentsHub.Install.Grants;

/// <summary>
///     Two grants per configured repository, none without a git path: the hub account reads the repository, git's
///     AppContainer reads and executes its <c>.git</c> only. Logged with purpose repository, so the stale filter removes
///     them and never a memory root's row.
/// </summary>
public static class RepoGrants
{
    public const string Purpose = "repository";

    /// <summary>Must equal the hub's <c>GitProcess.ContainerName</c>.</summary>
    public const string ContainerName = "AgentsHub.Git";

    public const string AccountHolder = "the hub account";

    public const string ContainerHolder = "git's container " + ContainerName;

    /// <summary>Each RepoPath once, with the index of the first root naming it.</summary>
    public static IReadOnlyList<(string Path, int Index)> Configured(IReadOnlyList<MemoryRoot> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<(string, int)> found = [];
        foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r.RepoPath)))
        {
            var path = Path.IsPathFullyQualified(root.RepoPath!) ? GrantPaths.Full(root.RepoPath!) : root.RepoPath!;
            if (seen.Add(path))
                found.Add((path, root.Index));
        }

        return found;
    }

    /// <summary>A skipped grant blocks.</summary>
    public static IReadOnlyList<PlannedGrant> Plan(GrantGuard guard, IReadOnlyList<MemoryRoot> roots, string? gitPath, string accountSid,
        IReadOnlyList<string> accountSids, string containerSid)
    {
        ArgumentNullException.ThrowIfNull(guard);
        if (string.IsNullOrEmpty(gitPath))
            return [];
        List<PlannedGrant> plan = [];
        foreach (var (path, index) in Configured(roots))
        {
            var why = $"repository of memory root {index} (Graph__GitPath)";
            var refusal = guard.Refusal(path);
            var read = GrantEntries.Plan(guard, new GrantRequest(path, PlannedGrant.DirectoryKind, GrantSpec.Tree, accountSid, accountSids,
                $"{why}: the hub reads the files facts cite", Purpose, AccountHolder), refusal);
            var gitDir = Path.Combine(path, ".git");
            var gitRefusal = refusal is not null ? $"its repository is refused: {refusal}" : GitDirRefusal(guard, gitDir);
            var git = GrantEntries.Plan(guard, new GrantRequest(gitDir, PlannedGrant.DirectoryKind, GrantSpec.TreeExecute, containerSid, [containerSid],
                $"{why}: git reads it in its container {ContainerName}", Purpose, ContainerHolder), gitRefusal);
            if (git.Action != GrantAction.Skip)
                git = AccessReading.HasOwn(guard.Machine.AccessControl.Read(gitDir)?.Dacl, containerSid, GrantSpec.TreeExecute)
                    ? git with { Action = GrantAction.Present, Reason = "git's container has read and execute by its own entry already" }
                    : git with { Action = GrantAction.Grant, Reason = null };
            plan.Add(read.Action == GrantAction.Skip ? read with { Blocks = true } : read);
            plan.Add(git.Action == GrantAction.Skip ? git with { Blocks = true } : git);
        }

        return plan;
    }

    /// <summary>
    ///     Selects by the purpose only, so a memory root's row of the same account and right is never taken.
    /// </summary>
    public static Func<GrantRow, bool> StaleFilter(IReadOnlyList<MemoryRoot> roots, string? gitPath)
    {
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(gitPath))
        {
            foreach (var (path, _) in Configured(roots))
            {
                keep.Add(path);
                keep.Add(Path.Combine(path, ".git"));
            }
        }

        return row => string.Equals(row.Purpose, Purpose, StringComparison.Ordinal) && !keep.Contains(row.Path.TrimEnd('\\'));
    }

    /// <summary>The hub account's grants are read back with its SIDs, the container's with its own.</summary>
    public static GrantRun Apply(GrantGuard guard, InstallLog log, IReadOnlyList<PlannedGrant> plan, IReadOnlyList<string> accountSids, string containerSid)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var account = GrantApplier.Apply(guard, log, [.. plan.Where(g => !IsContainer(g, containerSid))], accountSids);
        if (account.Failed)
            return account;
        var container = GrantApplier.Apply(guard, log, [.. plan.Where(g => IsContainer(g, containerSid))], [containerSid]);
        return new GrantRun([.. account.Lines, .. container.Lines], container.Failure);
    }

    private static bool IsContainer(PlannedGrant grant, string containerSid)
    {
        return string.Equals(grant.Sid, containerSid, StringComparison.OrdinalIgnoreCase);
    }

    private static string? GitDirRefusal(GrantGuard guard, string gitDir)
    {
        return guard.Machine.Files.Stat(gitDir) is { IsDirectory: false }
            ? "is a file (a gitdir: redirect): the hub reads only a repository whose .git is its own directory"
            : null;
    }
}
