using System.Globalization;

namespace AgentsHub.Install.Settings;

/// <summary>Reads the service's <c>NAME=value</c> Environment lines.</summary>
public static class SettingLines
{
    private const string RootPrefix = "Memory__Roots__";

    /// <summary>Name matched in any case; null when absent.</summary>
    public static string? ValueOf(IReadOnlyList<string> lines, string name)
    {
        var prefix = name + "=";
        return lines.FirstOrDefault(l => l.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))?[prefix.Length..];
    }

    public static string NameOf(string line)
    {
        var at = line.IndexOf('=', StringComparison.Ordinal);
        return at < 0 ? line : line[..at];
    }

    /// <summary>In index order.</summary>
    public static IReadOnlyList<MemoryRootSetting> MemoryRoots(IReadOnlyList<string> lines)
    {
        return
        [
            .. lines.Select(RootIndex).OfType<int>().Distinct().Order().Select(i => new MemoryRootSetting(i,
                ValueOf(lines, Root(i, "Path")), ValueOf(lines, Root(i, "Org")), ValueOf(lines, Root(i, "RepoPath")))),
        ];
    }

    private static string Root(int index, string field)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{RootPrefix}{index}__{field}");
    }

    private static int? RootIndex(string line)
    {
        if (!line.StartsWith(RootPrefix, StringComparison.OrdinalIgnoreCase))
            return null;
        var rest = line.AsSpan(RootPrefix.Length);
        var end = rest.IndexOf("__", StringComparison.Ordinal);
        return end > 0 && int.TryParse(rest[..end], NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            ? index
            : null;
    }
}
