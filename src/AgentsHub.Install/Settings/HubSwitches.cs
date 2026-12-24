namespace AgentsHub.Install.Settings;

/// <summary>The hub's switches in their order and the start rule the hub applies to them.</summary>
public static class HubSwitches
{
    public const string Graph = "Graph";
    public const string Memory = "Memory";
    public const string Search = "Search";

    public static readonly IReadOnlyList<string> Names = [Graph, Memory, Search, "Scheduling"];

    /// <summary>The hub refuses to start when a switch's prerequisite is off.</summary>
    private static readonly (string Switch, string Needs)[] Dependencies =
    [
        (Memory, Graph),
        (Search, Memory),
        ("Scheduling", Memory),
    ];

    public static string Key(string name)
    {
        return name + "__Enabled";
    }

    /// <summary>In switch order.</summary>
    public static IReadOnlyList<string> Enabled(IReadOnlyList<string> lines)
    {
        return
        [
            .. Names.Where(n =>
                string.Equals(SettingLines.ValueOf(lines, Key(n)), "true", StringComparison.OrdinalIgnoreCase)),
        ];
    }

    /// <summary>Null when the hub would start.</summary>
    public static string? Problem(IReadOnlyCollection<string> on)
    {
        foreach (var (name, needs) in Dependencies)
            if (on.Contains(name, StringComparer.Ordinal) && !on.Contains(needs, StringComparer.Ordinal))
                return $"{name} needs {needs}";
        return null;
    }

    /// <summary>Matched in any case.</summary>
    public static string? Known(string name)
    {
        return Names.FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
    }
}
