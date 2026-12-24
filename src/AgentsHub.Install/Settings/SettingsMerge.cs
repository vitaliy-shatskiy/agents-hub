namespace AgentsHub.Install.Settings;

/// <summary>The service's Environment after a run.</summary>
public static class SettingsMerge
{
    /// <summary>
    ///     Hub lines, one line per switch, then the config file's lines (null: no file, so the existing ones). An upgrade alone
    ///     never turns a switch on; a managed key never comes from the carried-over lines.
    /// </summary>
    public static IReadOnlyList<string> Merge(IReadOnlyList<string> existing, IReadOnlyList<string> hubLines,
        IReadOnlyList<string>? configLines, IReadOnlyCollection<string> enable, IReadOnlyCollection<string> disable)
    {
        var was = HubSwitches.Enabled(existing);
        var switches = HubSwitches.Names.Select(n =>
        {
            var on = (was.Contains(n, StringComparer.Ordinal) || enable.Contains(n, StringComparer.Ordinal)) &&
                     !disable.Contains(n, StringComparer.Ordinal);
            return $"{HubSwitches.Key(n)}={(on ? "true" : "false")}";
        });
        var other = (configLines ?? existing).Where(l => !string.IsNullOrEmpty(l) && !ManagedKeys.IsManaged(l));
        return [.. hubLines, .. switches, .. other];
    }
}
