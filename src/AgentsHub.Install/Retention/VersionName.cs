using System.Text.RegularExpressions;

namespace AgentsHub.Install.Retention;

/// <summary>
///     A bin directory's name read as <c>&lt;version&gt;[.&lt;yyyyMMddHHmmss&gt;[-n]]</c> with an optional leftover suffix
///     <c>.new-&lt;32 hex&gt;</c> / <c>.old-&lt;32 hex&gt;</c>; both parts compare case-insensitively.
/// </summary>
public sealed partial record VersionName(string Key, string? Leftover)
{
    /// <summary>A directory renamed aside before its deletion.</summary>
    public const string Old = "old";

    /// <summary>Null for an empty name.</summary>
    public static VersionName? Parse(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var match = Pattern().Match(name);
        if (!match.Success)
            return null;
        var left = match.Groups["left"];
        return new VersionName(match.Groups["key"].Value, left.Success ? left.Value : null);
    }

    [GeneratedRegex(@"^(?<key>.+?)(\.\d{14}(-\d+)?)?(\.(?<left>new|old)-[0-9a-f]{32})?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, 1000)]
    private static partial Regex Pattern();
}
