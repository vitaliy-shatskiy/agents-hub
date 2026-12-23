using System.Globalization;

namespace AgentsHub.Install.Upgrade;

/// <summary>The lines about the writes accepted since the snapshot.</summary>
public static class AcceptedText
{
    public const string NotCounted = "not counted";

    /// <summary><paramref name="count" /> is a number, <see cref="NotCounted" /> or null (unknown).</summary>
    public static string Count(string? count, long first, long last)
    {
        var n = count ?? "unknown";
        var range = long.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
            ? string.Create(CultureInfo.InvariantCulture, $" (Seq {first}-{last})")
            : "";
        return $"writes accepted since the snapshot: {n}{range}";
    }

    public static string Alarm(IEnumerable<string> dirs, string leaf)
    {
        return
            $"ALARM: those writes are only in {string.Join(", ", dirs.Select(d => Path.Join(d, leaf)))}; nothing replays them - docs/operations.md, Restore";
    }
}
