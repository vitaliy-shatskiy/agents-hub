namespace AgentsHub.Install.Settings;

/// <summary>
///     Keys the installer writes itself: refused in a config file and never taken from the old Environment by a merge, in
///     the <c>__</c> and the <c>:</c> spelling.
/// </summary>
public static class ManagedKeys
{
    /// <summary>Writer is the text a config-file refusal names.</summary>
    public static readonly IReadOnlyList<(string Key, string Writer)> Table =
    [
        ("Site__PersistedOnly", "the site lines"),
        ("Site__EcoFlagPath", "the site lines"),
        ("Embedding__PowerFlagPath", "the site lines"),
        ("AgentUsage__Snapshot", "the agent usage snapshot and task options"),
        ("AgentUsage__Task", "the agent usage snapshot and task options"),
        ("Graph__GitPath", "the git path option"),
        ("HookPerf__Journal", "the hook journal directory option"),
    ];

    /// <summary>Null when the table does not manage the key.</summary>
    public static string? WriterOf(string key)
    {
        return Table.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase)).Writer;
    }

    /// <summary>A Hub line, a table key or a switch.</summary>
    public static bool IsManaged(string line)
    {
        var name = SettingLines.NameOf(line).Replace(":", "__", StringComparison.Ordinal);
        return name.StartsWith("Hub__", StringComparison.OrdinalIgnoreCase) || WriterOf(name) is not null ||
               HubSwitches.Names.Any(s => string.Equals(name, HubSwitches.Key(s), StringComparison.OrdinalIgnoreCase));
    }
}
