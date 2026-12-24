using System.Globalization;
using AgentsHub.Contracts;

namespace AgentsHub.Install.Settings;

/// <summary>The lines the installer writes on every run, before the switches.</summary>
public static class HubLines
{
    /// <summary>Must equal SiteOptions.DefaultPort; without the line the site is off.</summary>
    public const int SitePort = 18960;

    public const string DefaultUsageTask = "AgentsHubUsageExport";

    /// <summary>Must equal ServerIdentity.DefaultPipeName.</summary>
    public const string PipeName = "agents-hub";

    /// <summary>
    ///     The parent of the database's <c>data\</c> folder, as <see cref="Build" /> writes it; null when the database lies
    ///     anywhere else.
    /// </summary>
    public static string? DataDirOf(string dataPath)
    {
        ArgumentNullException.ThrowIfNull(dataPath);
        var folder = Path.GetDirectoryName(dataPath);
        return string.Equals(Path.GetFileName(folder), "data", StringComparison.OrdinalIgnoreCase) && Path.GetDirectoryName(folder) is { Length: > 0 } dir
            ? dir
            : null;
    }

    /// <summary>In the order the service's Environment keeps them.</summary>
    public static IReadOnlyList<string> Build(HubLineValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        List<string> lines =
        [
            $"Hub__DataPath={Path.Join(values.DataDir, "data", "hub.db")}",
            $"Hub__QueueDir={values.QueueDir}",
            $"HookPerf__Journal={Path.Join(values.HookJournalDir, HookRunJournal.FileName)}",
            $"Hub__BackupDir={values.BackupDir}",
            $"Hub__PipeName={PipeName}",
            $"Hub__OwnerSid={values.OwnerSid}",
            string.Create(CultureInfo.InvariantCulture, $"Hub__SitePort={SitePort}"),
            "Site__PersistedOnly=true",
        ];
        // an absent optional section writes no line at all, never an empty value (D1)
        if (values.EcoFlagPath.Length > 0)
            lines.AddRange([$"Site__EcoFlagPath={values.EcoFlagPath}", $"Embedding__PowerFlagPath={values.EcoFlagPath}"]);
        if (values.AgentUsageSnapshot.Length > 0)
            lines.AddRange([$"AgentUsage__Snapshot={values.AgentUsageSnapshot}", $"AgentUsage__Task={values.AgentUsageTask}"]);
        if (values.GitPath.Length > 0)
            lines.Add($"Graph__GitPath={values.GitPath}");
        return lines;
    }
}
