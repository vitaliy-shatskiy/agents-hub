using System.Globalization;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     Points the junction <c>&lt;bin&gt;\current</c> at a version directory in one step, so a kill leaves the old link or the
///     new one. A <c>current</c> that is not a junction is never replaced.
/// </summary>
public static class CurrentLink
{
    public const string Name = "current";

    private const string NewPrefix = Name + ".new-";

    /// <summary>The directory of the installed CLI that stays the same over every version: what goes on PATH.</summary>
    public static string CliIn(string binDir)
    {
        return Path.Join(binDir, Name, "cli");
    }

    /// <summary>Null when <c>current</c> now points at the version; else why it stayed as it was.</summary>
    public static string? Set(InstallMachine machine, string binDir, string versionDir, Func<string>? newId = null)
    {
        ArgumentNullException.ThrowIfNull(machine);
        var bin = Path.TrimEndingDirectorySeparator(Path.GetFullPath(binDir));
        var target = Path.Join(bin, Path.GetFileName(Path.TrimEndingDirectorySeparator(versionDir)));
        var current = Path.Join(bin, Name);
        if (machine.Files.Stat(target) is not { IsDirectory: true, IsReparsePoint: false })
            return $"{target} is not a version directory: {current} stays as it was";
        if (machine.Files.Stat(current) is not null && machine.Links.Read(current) is not { Kind: LinkKind.Junction })
            return $"{current} exists and is not a junction: move it away by hand, then run again";
        // left by an interrupted run; removing a junction never touches what it points at
        foreach (var stale in machine.Files.List(bin).Where(p =>
                     Path.GetFileName(p).StartsWith(NewPrefix, StringComparison.OrdinalIgnoreCase) &&
                     machine.Links.Read(p) is { Kind: LinkKind.Junction }))
            machine.Links.Delete(stale);
        var made = Path.Join(bin, string.Create(CultureInfo.InvariantCulture, $"{NewPrefix}{(newId ?? NewId)()}"));
        machine.Links.CreateJunction(made, target);
        try
        {
            machine.Links.ReplaceJunction(made, current);
            return null;
        }
        catch (Exception e) when (StepFailure.Is(e))
        {
            machine.Links.Delete(made);
            return $"{current} could not be pointed at {target} ({StepFailure.Message(e)}): it stays as it was";
        }
    }

    /// <summary><see cref="Set" /> for steps that fail by throwing.</summary>
    public static void Point(InstallMachine machine, string binDir, string versionDir)
    {
        if (Set(machine, binDir, versionDir) is { } refused)
            throw new IOException(refused);
    }

    private static string NewId()
    {
        return Guid.NewGuid().ToString("N");
    }
}
