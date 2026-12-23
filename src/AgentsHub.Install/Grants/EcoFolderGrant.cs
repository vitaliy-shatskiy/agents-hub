using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Grants;

/// <summary>
///     The eco flag's folder, one of its own outside profiles, hub and protected directories: closed to the owner's user
///     (Modify), SYSTEM and Administrators (Full), and read for the hub account through a logged grant.
/// </summary>
public static class EcoFolderGrant
{
    private const string System = WellKnownSids.LocalSystem;
    private const string Administrators = WellKnownSids.Administrators;
    private const int FullControl = 0x1F01FF;

    /// <summary>Why the path may not be the eco flag; null when it may.</summary>
    public static string? Refusal(GrantGuard guard, string flagPath, IReadOnlyList<string> hubDirs)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(flagPath);
        if (FormRefusal(guard, flagPath) is { } form)
            return form;
        var full = Path.GetFullPath(flagPath);
        var dir = Path.GetDirectoryName(full);
        if (dir is null || Path.GetFileName(full).Length == 0 || GrantPaths.IsDriveRoot(dir))
            return "its folder is a drive root: the flag needs a folder of its own";
        var finalDir = guard.FinalPlace(dir);
        if (finalDir is null)
            return $"its folder {dir} cannot be resolved to its final path (it cannot be opened)";
        var moved = !GrantPaths.Same(finalDir, dir);
        if (moved && finalDir.Length <= 3)
            return $"its folder is a drive root (the final path of {dir} is {finalDir}): the flag needs a folder of its own";
        if (PlaceRefusal(guard, dir, dir, hubDirs, false) is { } given)
            return given;
        if (moved && PlaceRefusal(guard, finalDir, $"{dir} (final path {finalDir})", hubDirs, true) is { } final)
            return final;
        return guard.Refusal(dir, [], true, guard.Places.ProtectedAndProfiles) is { } guarded ? $"its folder {dir}: {guarded}" : null;
    }

    /// <summary>Must run first: the later checks compare paths, so no link may lead to the folder.</summary>
    private static string? FormRefusal(GrantGuard guard, string flagPath)
    {
        if (flagPath.Contains('%', StringComparison.Ordinal))
            return "names an environment variable, which the hub account expands differently: write the full path";
        if (GrantPaths.NotLocalDrive(flagPath))
            return @"not a local drive path (\\?\, \??\, a share): write C:\...";
        if (!Path.IsPathFullyQualified(flagPath))
            return "not a full path";
        var dir = Path.GetDirectoryName(Path.GetFullPath(flagPath));
        if (dir is null)
            return null;
        var real = guard.Resolve(dir);
        if (real.Real is null)
            return $"the link {real.Link} on the way to its folder cannot be resolved";
        return real.Link is null ? null : $"its folder lies behind the link {real.Link} (the real folder: {real.Real}): name a folder no link leads to";
    }

    public static EcoFolderPlan Plan(GrantGuard guard, string flagPath, string ownerSid, string accountSid, IReadOnlyList<string> hubDirs)
    {
        ArgumentNullException.ThrowIfNull(guard);
        if (Refusal(guard, flagPath, hubDirs) is { } refusal)
            return new EcoFolderPlan(null, flagPath, EcoFolderAction.Skip, refusal);
        var full = Path.GetFullPath(flagPath);
        var dir = Path.GetDirectoryName(full)!; // Refusal refused a flag without a folder
        var skip = new EcoFolderPlan(dir, flagPath, EcoFolderAction.Skip, null);
        if (!guard.IsDirectory(Path.GetDirectoryName(dir) ?? dir))
            return skip with { Reason = $"the parent of {dir} does not exist" };
        var facts = guard.Machine.Files.Stat(dir);
        if (facts is null)
            return skip with { Action = EcoFolderAction.Create };
        if (!facts.IsDirectory)
            return skip with { Reason = $"{dir} is a file" };
        if (guard.IsLink(dir))
            return skip with { Reason = $"{dir} is a link: a grant on it would land on another path" };
        return Contents(guard, dir, Path.GetFileNameWithoutExtension(full), ownerSid) is { } problem
            ? skip with { Reason = problem.Reason }
            : FolderState(guard, skip, ownerSid, accountSid);
    }

    /// <summary>Creates and closes the folder as planned, then makes the read grant through the log.</summary>
    public static GrantRun Apply(GrantGuard guard, InstallLog log, EcoFolderPlan plan, string ownerSid, string accountSid,
        IReadOnlyList<string> accountSids)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Action == EcoFolderAction.Skip || plan.Path is null)
            return new GrantRun([], $"the eco flag {plan.Flag}: {plan.Reason}");
        if (plan.Action == EcoFolderAction.Present)
            return new GrantRun([$"eco flag folder {plan.Path}: the owner's user Modify, SYSTEM and Administrators Full, the hub account Read, nobody else - nothing to do"], null);
        List<string> lines = [];
        if (plan.Action == EcoFolderAction.Create)
        {
            guard.Machine.Files.CreateDirectory(plan.Path);
            lines.Add($"eco flag folder {plan.Path}: created");
        }

        if (plan.Action is EcoFolderAction.Create or EcoFolderAction.Close)
        {
            if (Close(guard, plan.Path, ownerSid) is { } failure)
                return new GrantRun(lines, failure);
            lines.Add($"eco flag folder {plan.Path}: closed - the owner's user Modify, SYSTEM and Administrators Full, nobody else");
        }

        var grant = GrantEntries.Plan(guard, new GrantRequest(plan.Path, PlannedGrant.DirectoryKind, GrantSpec.Tree, accountSid, accountSids,
            $"eco flag {Path.GetFileName(plan.Flag)} (D127): the site's status bar reads it"), null);
        var run = GrantApplier.Apply(guard, log, [grant], accountSids);
        return new GrantRun([.. lines, .. run.Lines], run.Failure);
    }

    private static string? Close(GrantGuard guard, string dir, string ownerSid)
    {
        const AceInheritance both = AceInheritance.ObjectInherit | AceInheritance.ContainerInherit;
        var acl = guard.Machine.AccessControl;
        acl.Protect(dir,
        [
            new AccessEntry(ownerSid, AceKind.Allow, GrantSpec.ModifyMask, both),
            new AccessEntry(System, AceKind.Allow, FullControl, both),
            new AccessEntry(Administrators, AceKind.Allow, FullControl, both),
        ]);
        foreach (var file in guard.Machine.Files.List(dir).Where(p => !guard.IsDirectory(p)))
        {
            // the plan refused links, but one may have appeared since
            if (guard.Machine.Links.Read(file) is not null)
                return $"{file} is a link: not reset (its access list is shared with a file elsewhere)";
            acl.Reset(file);
        }

        return null;
    }

    private static EcoFolderPlan? Contents(GrantGuard guard, string dir, string stem, string ownerSid)
    {
        var bad = new EcoFolderPlan(dir, "", EcoFolderAction.Skip, null);
        var children = guard.Machine.Files.List(dir);
        var others = children.Where(c => guard.IsDirectory(c) ||
                                         !Path.GetFileName(c).StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase)).ToList();
        if (others.Count > 0)
            return bad with
            {
                Reason = $"{dir} holds more than the flag's files ({stem}.*: {string.Join(", ", others.Take(3).Select(Path.GetFileName))}): the hub account would read it too - move it, or name a folder of its own",
            };
        foreach (var file in children)
        {
            // a link shares its access list with a file elsewhere: a reset or the folder's grant would open that file
            if (guard.Machine.Links.Read(file) is not null || guard.Machine.Files.Stat(file) is { IsReparsePoint: true })
                return bad with { Reason = $"{file} is a reparse point (a link): its access list is shared with a file elsewhere - remove it, then run again" };
            var security = guard.Machine.AccessControl.Read(file);
            if (security is null)
                return bad with { Reason = $"the access list of {file} cannot be read" };
            if (!IsTrustedOwner(security.Owner, ownerSid))
                return bad with { Reason = $"{file} is owned by {security.Owner}, not by Administrators, SYSTEM or the owner's user: inspect it, remove it, then run again" };
        }

        return null;
    }

    private static EcoFolderPlan FolderState(GrantGuard guard, EcoFolderPlan plan, string ownerSid, string accountSid)
    {
        var dir = plan.Path!; // set by Plan before it gets here
        var security = guard.Machine.AccessControl.Read(dir);
        if (security is null)
            return plan with { Reason = "its access list cannot be read" };
        if (!IsTrustedOwner(security.Owner, ownerSid))
            return plan with { Reason = $"{dir} is owned by {security.Owner}, not by Administrators, SYSTEM or the owner's user: inspect it, remove it, then run again" };
        var dacl = security.Dacl ?? [];
        var strangers = dacl.Where(e => !new[] { ownerSid, accountSid, System, Administrators }.Contains(e.Sid, StringComparer.OrdinalIgnoreCase))
            .Select(e => e.Sid).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
        var inherited = dacl.Any(e => e.Inheritance.HasFlag(AceInheritance.Inherited));
        var explicitOn = guard.Machine.Files.List(dir).Where(f => guard.Machine.AccessControl.Read(f) is { } s &&
                                                                 (s.Protected || (s.Dacl ?? []).Any(e => !e.Inheritance.HasFlag(AceInheritance.Inherited))))
            .Select(Path.GetFileName).ToList();
        if (strangers.Count > 0 || inherited || explicitOn.Count > 0 || !security.Protected || security.Dacl is null ||
            !AccessReading.HasOwn(security.Dacl, ownerSid, GrantSpec.TreeModify))
            return plan with
            {
                Action = EcoFolderAction.Close,
                Reason = (strangers.Count > 0 ? $"entries of {string.Join(", ", strangers)} are removed" : "nobody else has an entry") + "; " +
                         (inherited || !security.Protected ? "inheritance is cut; " : "") +
                         (explicitOn.Count > 0 ? $"the entries of its own on {string.Join(", ", explicitOn)} are reset to the folder's; " : "") +
                         "the owner's user gets Modify, SYSTEM and Administrators Full",
            };
        return plan with { Action = AccessReading.Read(security.Dacl, [accountSid]).Explicit ? EcoFolderAction.Present : EcoFolderAction.Grant };
    }

    private static bool IsTrustedOwner(string owner, string ownerSid)
    {
        return new[] { Administrators, System, ownerSid }.Contains(owner, StringComparer.OrdinalIgnoreCase);
    }

    private static string? PlaceRefusal(GrantGuard guard, string place, string name, IReadOnlyList<string> hubDirs, bool alsoFinal)
    {
        IReadOnlyList<string> Forms(IEnumerable<string> list)
        {
            var given = list.Where(p => !string.IsNullOrEmpty(p)).ToList();
            return alsoFinal ? [.. given, .. given.Where(guard.IsDirectory).Select(guard.FinalPath).OfType<string>()] : given;
        }

        if (Forms(hubDirs).FirstOrDefault(h => GrantPaths.Overlap(h, place)) is { } hub)
            return $"its folder {name} is in or above the hub's own {hub}";
        if (Forms(guard.Places.ProfileRoots).FirstOrDefault(p => GrantPaths.Overlap(p, place)) is { } profile)
            return $"its folder {name} is in or above the user profiles ({profile}): the hub account would read the owner's files - use a folder of its own, outside every profile";
        return Forms(guard.Places.ProtectedOutsideProfiles).FirstOrDefault(p => GrantPaths.IsOrContains(place, p)) is { } protectedDir
            ? $"its folder {name} is or contains {protectedDir}"
            : null;
    }
}
