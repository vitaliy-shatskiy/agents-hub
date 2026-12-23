using System.Globalization;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Retention;

/// <summary>
///     Removes, best effort, the bin directories nothing is meant to run from any more; the given paths and what
///     <c>bin\current</c> points to are always kept. Each call returns one line per directory skipped or left behind.
/// </summary>
public sealed class BinRetention(InstallMachine machine, Func<string>? newId = null)
{
    /// <summary>Versions kept besides current, the replaced one counted among them.</summary>
    public const int FirstInstallRetain = 2;

    /// <summary>Current and its rollback.</summary>
    public const int UpgradeRetain = 1;

    private const string CurrentLink = "current";

    /// <summary>Never a failure: a failed cleanup is one line.</summary>
    public IReadOnlyList<string> AfterFirstInstall(string binDir, string version, string installedDir)
    {
        return BestEffort(() => Prune(binDir, version, [installedDir], FirstInstallRetain),
            $"superseded directories of {version} not cleared");
    }

    /// <summary>After a verified upgrade only.</summary>
    public IReadOnlyList<string> AfterUpgrade(string binDir, string version, string stageDir, string liveDir)
    {
        return BestEffort(() => Prune(binDir, version, [stageDir, liveDir], UpgradeRetain),
            $"superseded directories of {version} not cleared");
    }

    /// <summary>What <see cref="AfterUpgrade" /> would remove once current points to the stage.</summary>
    public IReadOnlyList<string> PreviewUpgrade(string binDir, string version, string stageDir, string liveDir)
    {
        return BestEffort(() => DryRun(binDir, version, [stageDir, liveDir], UpgradeRetain, stageDir),
            @"the bin\ cleanup could not be listed");
    }

    /// <summary>Each directory is renamed <c>&lt;name&gt;.old-&lt;id&gt;</c> before its deletion.</summary>
    public IReadOnlyList<string> Prune(string binDir, string version, IReadOnlyList<string> keep, int retain)
    {
        return Run(binDir, version, keep, retain, null);
    }

    /// <summary>
    ///     Deletes and renames nothing. <c>bin\current</c> is read as pointing to <paramref name="nextCurrent" />, since before
    ///     the swap it still names the rollback.
    /// </summary>
    public IReadOnlyList<string> DryRun(string binDir, string version, IReadOnlyList<string> keep, int retain,
        string nextCurrent)
    {
        ArgumentNullException.ThrowIfNull(nextCurrent);
        return Run(binDir, version, keep, retain, nextCurrent);
    }

    private List<string> Run(string binDir, string version, IReadOnlyList<string> keep, int retain, string? nextCurrent)
    {
        ArgumentNullException.ThrowIfNull(binDir);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(keep);
        var bin = Full(binDir);
        var kept = keep.Where(k => !string.IsNullOrEmpty(k)).Select(Full).ToList();
        var target = nextCurrent is not null ? Full(nextCurrent) : CurrentTarget(bin);
        var older = RetentionPlan.For(VersionDirectory.List(machine.Files, bin), version, kept, target, retain).Remove;
        if (target is not null)
            kept.Add(target);
        // Windows reports the path a program was started by, so one started through current may run any version: every
        // directory is skipped then
        var programs = machine.Processes.Running().Select(p => p.ImagePath).OfType<string>().ToList();
        if (Under(programs, Path.Combine(bin, CurrentLink)) is { } viaCurrent)
            return [$"skipped the superseded directories of {version} and older versions: {viaCurrent} runs and may be one of them; a later install removes them"];
        var lines = new List<string>();
        foreach (var dir in machine.Files.List(bin))
        {
            if (!IsSuperseded(dir, version, older) || kept.Exists(k => RetentionPlan.SamePath(k, dir)))
                continue;
            if (machine.Files.Stat(dir) is not { IsDirectory: true } facts)
                continue;
            if (facts.IsReparsePoint)
                lines.Add($"skipped {dir}: a link");
            else if (Under(programs, dir) is { } runs)
                lines.Add($"skipped {dir}: in use ({runs} runs); a later install removes it");
            else if (nextCurrent is not null)
                lines.Add($"would remove {dir}");
            else if (Remove(dir) is { } line)
                lines.Add(line);
        }

        return lines;
    }

    private static bool IsSuperseded(string dir, string version, IReadOnlyList<string> older)
    {
        var name = VersionName.Parse(Path.GetFileName(dir));
        var own = name is not null && string.Equals(name.Key, version, StringComparison.OrdinalIgnoreCase);
        return own || older.Contains(dir, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Null when the directory is gone.</summary>
    private string? Remove(string dir)
    {
        var aside = string.Equals(VersionName.Parse(Path.GetFileName(dir))?.Leftover, VersionName.Old,
            StringComparison.OrdinalIgnoreCase)
            ? dir
            : string.Create(CultureInfo.InvariantCulture, $"{dir}.old-{NewId()}");
        if (!string.Equals(aside, dir, StringComparison.Ordinal))
        {
            try
            {
                // Windows renames a directory a program runs from, so the process check comes first; a refused rename means a
                // file in it is open
                machine.Files.Move(dir, aside);
            }
            catch (Exception e) when (PortFailure.Is(e))
            {
                return $"skipped {dir}: in use ({e.GetBaseException().Message.Trim()}); a later install removes it";
            }
        }

        try
        {
            machine.Files.DeleteTree(aside);
            return null;
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            return $"left behind {aside} ({e.GetBaseException().Message.Trim()}); a later install removes it";
        }
    }

    private string? CurrentTarget(string bin)
    {
        var target = machine.Links.Read(Path.Combine(bin, CurrentLink))?.Target;
        return target is null ? null : Full(Path.GetFullPath(target, bin));
    }

    private static string? Under(IEnumerable<string> programs, string dir)
    {
        var prefix = dir.TrimEnd('\\') + "\\";
        return programs.FirstOrDefault(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    private string NewId()
    {
        return newId?.Invoke() ?? Guid.NewGuid().ToString("N");
    }

    private static string Full(string path)
    {
        return Path.GetFullPath(path).TrimEnd('\\');
    }

    private static List<string> BestEffort(Func<IReadOnlyList<string>> run, string failed)
    {
        try
        {
            return [.. run()];
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            return [$"{failed}: {e.GetBaseException().Message.Trim()}"];
        }
    }
}
