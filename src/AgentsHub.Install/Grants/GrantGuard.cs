using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Grants;

/// <summary>
///     The guard every grant passes, at the plan and again just before the change. It judges the given path and its final
///     path (a subst drive, a short name, a reparse point). Default deny: what cannot be read is refused.
/// </summary>
public sealed class GrantGuard(InstallMachine machine, GrantPlaces places)
{
    public InstallMachine Machine { get; } = machine;

    public GrantPlaces Places { get; } = places;

    /// <summary>Null when the path may be granted.</summary>
    public string? Refusal(string path)
    {
        return Refusal(path, [], true, Places.Protected);
    }

    /// <summary>
    ///     Null when the path may be granted. A path not configured itself (<paramref name="isConfigured" /> false) is also
    ///     refused on a configured path's parent.
    /// </summary>
    public string? Refusal(string path, IReadOnlyList<string> configured, bool isConfigured, IReadOnlyList<string> protectedDirs)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (GrantPaths.FormRefusal(path) is { } form)
            return form;
        var full = Path.GetFullPath(path).TrimEnd('\\');
        if (GrantPaths.IsDriveRoot(full))
            return "a drive (or share) root";
        var real = Resolve(full);
        if (real.Link is not null)
            return $"is a link or lies behind the link {real.Link}: a grant on it would land on another path; " +
                   (real.Real is null ? "its target cannot be resolved" : $"configure the real path {real.Real}");
        if (ForbiddenPlace(full, protectedDirs, configured, isConfigured) is { } forbidden)
            return forbidden;
        var final = FinalPlace(full);
        if (final is null)
            return "its final path cannot be resolved (the directory cannot be opened): a grant on it could land anywhere";
        if (GrantPaths.NotLocalDrive(final))
            return $"lies on a share or device ({final}): write a local drive path";
        if (GrantPaths.Same(final, full))
            return null;
        if (final.Length <= 3)
            return $"a drive root (the final path of {full} is {final})";
        IReadOnlyList<string> all = [.. protectedDirs, .. protectedDirs.Where(IsDirectory).Select(FinalPath).OfType<string>()];
        return ForbiddenPlace(final, all, configured, isConfigured) is { } again ? $"its final path is {final}, which {again}" : null;
    }

    /// <summary>Replaces every link on the way with the directory it ends at.</summary>
    public RealDirectory Resolve(string path)
    {
        var full = GrantPaths.Full(path);
        var root = Path.GetPathRoot(full) ?? "";
        var current = root.TrimEnd('\\');
        string? firstLink = null;
        foreach (var part in full[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = current + "\\" + part;
            if (IsLink(next, out var target))
            {
                firstLink ??= next;
                if (target is null)
                    return new RealDirectory(null, firstLink);
                next = GrantPaths.Full(target);
            }

            current = next;
        }

        return new RealDirectory(current, firstLink);
    }

    /// <summary>
    ///     A junction, a symbolic link, or another reparse point whose final path is not its own. A cloud-files placeholder
    ///     resolves to itself and is none; an unreadable final path counts as a link.
    /// </summary>
    public bool IsLink(string path)
    {
        return IsLink(path, out _);
    }

    /// <summary>Windows' final path without <c>\\?\</c> and a trailing separator; null when unreadable.</summary>
    public string? FinalPath(string path)
    {
        var final = Machine.Links.FinalPath(path);
        if (final is null)
            return null;
        if (final.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            final = @"\\" + final[8..];
        else if (final.StartsWith(@"\\?\", StringComparison.Ordinal))
            final = final[4..];
        return final.Length > 3 ? final.TrimEnd('\\') : final;
    }

    /// <summary>
    ///     The final path of a directory that need not exist yet, from its nearest existing parent; null when that parent cannot
    ///     be resolved, the path itself when no parent exists.
    /// </summary>
    public string? FinalPlace(string path)
    {
        var full = GrantPaths.Full(path);
        var anchor = full;
        while (!string.IsNullOrEmpty(anchor) && !IsDirectory(anchor))
            anchor = Path.GetDirectoryName(anchor);
        if (string.IsNullOrEmpty(anchor))
            return full;
        var final = FinalPath(anchor);
        if (final is null)
            return null;
        anchor = GrantPaths.Full(anchor);
        return GrantPaths.Same(anchor, full) ? final : final.TrimEnd('\\') + "\\" + full[anchor.Length..].TrimStart('\\');
    }

    public bool IsDirectory(string path)
    {
        return Machine.Files.Stat(path) is { IsDirectory: true };
    }

    /// <summary>
    ///     Why <paramref name="full" /> gets no grant: it is or contains a protected directory, is a profile's <c>.claude*</c>
    ///     folder, or, when not configured itself, holds a configured path.
    /// </summary>
    public static string? ForbiddenPlace(string full, IReadOnlyList<string> protectedDirs, IReadOnlyList<string> configured, bool isConfigured)
    {
        ArgumentNullException.ThrowIfNull(protectedDirs);
        ArgumentNullException.ThrowIfNull(configured);
        var leaf = Path.GetFileName(full.TrimEnd('\\'));
        var parent = Path.GetDirectoryName(full.TrimEnd('\\'));
        foreach (var dir in protectedDirs)
        {
            if (GrantPaths.IsOrContains(full, dir))
                return $"is or contains {dir}";
            if (leaf.StartsWith(".claude", StringComparison.OrdinalIgnoreCase) && GrantPaths.Same(parent, dir))
                return $"is the Claude configuration folder {full} of {dir} (its credentials and transcripts): configure the memory directory under it";
        }

        if (isConfigured)
            return null;
        var holds = configured.FirstOrDefault(root => !string.IsNullOrEmpty(root) && GrantPaths.IsOrContains(full, root));
        return holds is null ? null : $"is or contains the configured path {holds}";
    }

    private bool IsLink(string path, out string? target)
    {
        target = null;
        var link = Machine.Links.Read(path);
        if (link is null)
            return false;
        var final = FinalPath(path);
        var own = Path.GetFullPath(path).TrimEnd('\\');
        if (link.Kind is not (LinkKind.Junction or LinkKind.SymbolicLink) && GrantPaths.Same(final, own))
            return false;
        // Windows reports a junction's final path as its target; the target read off the link is the fallback
        target = final is not null && !GrantPaths.Same(final, own) ? final : link.Target;
        return true;
    }
}
