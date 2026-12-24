using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Plan;

/// <summary>Which aghub an elevated run may start: the CLI beside the service, under <c>&lt;DataDir&gt;\bin</c> with no link on its way down.</summary>
public static class CliTrust
{
    /// <summary>Null when there is none. PATH is never searched.</summary>
    public static string? Beside(IFiles files, string serviceVersionDir)
    {
        ArgumentNullException.ThrowIfNull(files);
        return new[] { Path.Join(serviceVersionDir, "cli", "aghub.exe"), Path.Join(serviceVersionDir, "aghub.exe") }
            .FirstOrDefault(p => files.Stat(p) is { IsDirectory: false });
    }

    /// <summary>
    ///     Why an elevated run must not start <paramref name="cli" />; null when it may: it lies under <paramref name="binDir" />,
    ///     whose files only administrators can replace, with no link on the way down except <c>bin\current</c> into <c>bin</c>.
    /// </summary>
    public static string? Refusal(InstallMachine machine, string cli, string binDir)
    {
        ArgumentNullException.ThrowIfNull(machine);
        var bin = Path.TrimEndingDirectorySeparator(Path.GetFullPath(binDir));
        var full = Path.GetFullPath(cli);
        if (!full.StartsWith(bin + "\\", StringComparison.OrdinalIgnoreCase))
            return $"{full} is not under the service's binaries {bin}, the only place whose files administrators alone can replace";
        var current = Path.Join(bin, "current");
        if (full.StartsWith(current + "\\", StringComparison.OrdinalIgnoreCase) &&
            machine.Links.Read(current) is { Kind: LinkKind.Junction } link)
        {
            var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(link.Target ?? ""));
            if (!target.StartsWith(bin + "\\", StringComparison.OrdinalIgnoreCase))
                return $"{current} is a link to {target}, outside the service's binaries {bin}";
            full = target + full[current.Length..];
        }

        for (var path = full; path.Length > bin.Length; path = Path.GetDirectoryName(path) ?? "")
            if (machine.Files.Stat(path) is { IsReparsePoint: true })
                return $"{path} is a link";
        return null;
    }
}
