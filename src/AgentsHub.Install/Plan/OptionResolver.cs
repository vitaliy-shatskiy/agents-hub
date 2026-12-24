using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using AgentsHub.Install.Settings;

namespace AgentsHub.Install.Plan;

/// <summary>
///     Applies the defaults to the given options: where none was given, an installed service's registered value is kept and
///     printed.
/// </summary>
public static partial class OptionResolver
{
    private const int RegexTimeoutMs = 1000;

    /// <summary>The data directory's own folders a backup directory may not lie in.</summary>
    private static readonly string[] OwnDirs = ["data", "secrets", "bin"];

    /// <summary>False comes with the outcome that ends the run.</summary>
    public static bool TryResolve(PlanInputs inputs, IReadOnlyList<string> registered, PlanText text,
        [NotNullWhen(true)] out ResolvedOptions? resolved, [NotNullWhen(false)] out PlanOutcome? stop)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(text);
        resolved = null;
        var o = inputs.Options;
        var c = inputs.Commands;
        if (!TryNormalise(o.Enable, c.Flag("Enable"), out var enable, out var unknown) ||
            !TryNormalise(o.Disable, c.Flag("Disable"), out var disable, out unknown))
        {
            stop = text.BlockedAtOnce(unknown);
            return false;
        }

        var kept = new Kept(registered, text, c);
        var dataDir = o.DataDir;
        if (dataDir is null && kept.Value("Hub__DataPath") is { } dataPath)
        {
            if (HubLines.DataDirOf(dataPath) is not { } registeredDir)
            {
                stop = text.Failed("registered settings",
                    $"the existing service keeps its database at {dataPath}, not in a ...\\data directory: pass {c.Flag("DataDir")}");
                return false;
            }

            dataDir = kept.Say("DataDir", registeredDir);
        }

        var queueDir = o.QueueDir ?? kept.SayRegistered("QueueDir", "Hub__QueueDir");
        var hookJournalDir = o.HookJournalDir ?? (kept.Value("HookPerf__Journal") is { } journal
            ? kept.Say("HookJournalDir", Path.GetDirectoryName(journal) ?? journal)
            : null);
        var backupDir = o.BackupDir ?? kept.SayRegistered("BackupDir", "Hub__BackupDir");
        var ecoFlag = o.EcoFlagPath ?? kept.SayRegistered("EcoFlagPath", "Site__EcoFlagPath") ?? "";
        var snapshot = o.AgentUsageSnapshot ?? kept.SayRegistered("AgentUsageSnapshot", "AgentUsage__Snapshot") ?? "";
        var task = o.AgentUsageTask ?? (snapshot.Length > 0
            ? kept.SayRegistered("AgentUsageTask", "AgentUsage__Task") ?? HubLines.DefaultUsageTask
            : "");
        var gitPath = o.GitPath ?? kept.SayRegistered("GitPath", "Graph__GitPath") ?? "";

        var version = o.Version ?? inputs.Source.Version;
        if (VersionRefusal(version, c) is { } versionRefusal)
        {
            stop = text.Failed("version", versionRefusal);
            return false;
        }

        var data = Path.GetFullPath(dataDir ?? inputs.Defaults.DataDir);
        var backup = Path.TrimEndingDirectorySeparator(Path.GetFullPath(backupDir ?? Path.Join(data, "backup")));
        if (BackupRefusal(data, backup) is { } backupRefusal)
        {
            stop = text.Failed("version", backupRefusal);
            return false;
        }

        resolved = new ResolvedOptions
        {
            Given = o,
            Account = o.Account,
            DataDir = data,
            QueueDir = Path.GetFullPath(queueDir ?? inputs.Defaults.QueueDir),
            HookJournalDir = Path.GetFullPath(hookJournalDir ?? inputs.Defaults.HookJournalDir),
            BackupDir = backup,
            Version = version,
            Repo = inputs.Source.Root,
            Package = (inputs.Source as PackageFacts)?.Package,
            EcoFlagPath = ecoFlag,
            AgentUsageSnapshot = Path.IsPathFullyQualified(snapshot) ? Path.GetFullPath(snapshot) : snapshot,
            AgentUsageTask = task,
            GitPath = gitPath,
            Enable = enable,
            Disable = disable,
            OwnerSid = inputs.OwnerSid,
        };
        stop = null;
        return true;
    }

    /// <summary>A comma list in one item is split; false with the blocked line of an unknown name.</summary>
    private static bool TryNormalise(IReadOnlyList<string> given, string flag, out IReadOnlyList<string> names,
        out string unknown)
    {
        var known = new List<string>();
        names = known;
        unknown = "";
        foreach (var name in given.SelectMany(g => g.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)))
        {
            if (HubSwitches.Known(name) is not { } switchName)
            {
                unknown = $"{flag} '{name}' is not one of {string.Join(", ", HubSwitches.Names)}";
                return false;
            }

            known.Add(switchName);
        }

        return true;
    }

    private static string? VersionRefusal(string version, CommandNames c)
    {
        if (!VersionName().IsMatch(version))
            return $"version '{version}' is not a directory name";
        if (string.Equals(version, "current", StringComparison.OrdinalIgnoreCase))
            return $"version 'current' is the name of the link to the installed version: choose another {c.Flag("Version")}";
        return IsStampOrLeftover(version)
            ? $"version '{version}' ends like a directory this installer makes and deletes: choose another {c.Flag("Version")}"
            : null;
    }

    /// <summary>The names of a version's siblings and leftovers, which a later run deletes.</summary>
    internal static bool IsStampOrLeftover(string version)
    {
        return StampOrLeftover().IsMatch(version);
    }

    private static string? BackupRefusal(string dataDir, string backup)
    {
        var dataRoot = Path.TrimEndingDirectorySeparator(dataDir);
        if (string.Equals(backup, dataRoot, StringComparison.OrdinalIgnoreCase) ||
            dataRoot.StartsWith(backup + "\\", StringComparison.OrdinalIgnoreCase))
            return $"backup directory {backup} is the data directory or contains it";
        return OwnDirs
            .Where(own => (backup + "\\").StartsWith($"{dataRoot}\\{own}\\", StringComparison.OrdinalIgnoreCase))
            .Select(own => $"backup directory {backup} lies in {dataRoot}\\{own}")
            .FirstOrDefault();
    }

    [GeneratedRegex(@"^[A-Za-z0-9._-]+$", RegexOptions.None, RegexTimeoutMs)]
    private static partial Regex VersionName();

    [GeneratedRegex(@"\.\d{14}(-\d+)?$|\.(new|old)-[0-9a-f]{32}$", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture, RegexTimeoutMs)]
    private static partial Regex StampOrLeftover();

    /// <summary>The registered values a run keeps, each printed once.</summary>
    private sealed class Kept(IReadOnlyList<string> registered, PlanText text, CommandNames commands)
    {
        public string? Value(string key)
        {
            return SettingLines.ValueOf(registered, key) is { Length: > 0 } value ? value : null;
        }

        public string Say(string option, string value)
        {
            text.Plain($"kept from the existing service: {commands.Flag(option)} {value}");
            return value;
        }

        public string? SayRegistered(string option, string key)
        {
            return Value(key) is { } value ? Say(option, value) : null;
        }
    }
}
