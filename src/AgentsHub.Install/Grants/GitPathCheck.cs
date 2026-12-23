
namespace AgentsHub.Install.Grants;

/// <summary>
///     The git the hub runs as its account: refused unless only SYSTEM, Administrators and TrustedInstaller may change
///     git and every directory above it, since anyone else could plant a git.exe or a DLL it loads. The git a Git for
///     Windows wrapper starts is checked too.
/// </summary>
public static class GitPathCheck
{
    /// <summary>Refused in a config file; only the git path option sets it.</summary>
    public const string ManagedKey = "Graph__GitPath";

    private const int DriveRootAddMask = 0x2 | 0x4;


    private static readonly string[] Writers = [WellKnownSids.LocalSystem, WellKnownSids.Administrators, "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"];
    private static readonly string[] Builds = ["ucrt64", "mingw64", "clangarm64"];

    public static string? SettingLine(string? gitPath)
    {
        return string.IsNullOrEmpty(gitPath) ? null : $"{ManagedKey}={gitPath}";
    }

    /// <summary>Why the path may not be the git the hub runs; null when it may, or none is given.</summary>
    public static string? Refusal(GrantGuard guard, string? gitPath)
    {
        ArgumentNullException.ThrowIfNull(guard);
        if (string.IsNullOrEmpty(gitPath))
            return null;
        if (gitPath.Contains('%', StringComparison.Ordinal))
            return "names an environment variable, which the hub account expands differently: write the full path";
        if (GrantPaths.NotLocalDrive(gitPath))
            return @"not a local drive path (\\?\, \\.\, \??\, a share): write C:\...";
        if (!Path.IsPathFullyQualified(gitPath))
            return "not a full path: the hub never looks git up on PATH";
        if (gitPath.IndexOf(':', 2, StringComparison.Ordinal) >= 0)
            return "names a stream (a colon after the drive)";
        var full = Path.GetFullPath(gitPath);
        if (BinaryRefusal(guard, full) is { } refusal)
            return refusal;
        var root = Path.GetDirectoryName(Path.GetDirectoryName(full) ?? "");
        if (string.IsNullOrEmpty(root))
            return null;
        foreach (var started in Builds.Select(b => Path.Combine(root, b, "bin", "git.exe")).Where(p => guard.Machine.Files.Stat(p) is not null))
        {
            if (BinaryRefusal(guard, started) is { } again)
                return $"the git {full} starts: {again}";
        }

        return null;
    }

    private static string? BinaryRefusal(GrantGuard guard, string exe)
    {
        if (guard.Machine.Files.Stat(exe) is not { IsDirectory: false })
            return $"{exe} is not an existing file";
        if (guard.IsLink(exe))
            return $"{exe} is a link: name the real git.exe";
        var own = Path.GetDirectoryName(exe) ?? exe;
        if (guard.Resolve(own).Link is { } link)
            return $"{exe} lies behind the link {link}: name the real path";
        for (var onWay = exe; !string.IsNullOrEmpty(onWay); onWay = Path.GetDirectoryName(onWay))
        {
            var ignore = Path.GetDirectoryName(onWay) is not null || GrantPaths.Same(onWay, own) ? 0 : DriveRootAddMask;
            if (WriteAccess.Problem(guard.Machine.AccessControl, onWay, Writers, ignore) is { } problem)
                return $"{problem} - only SYSTEM, Administrators and TrustedInstaller may change git and the directories above it (a planted git.exe would run as the hub account)";
        }

        return null;
    }
}
