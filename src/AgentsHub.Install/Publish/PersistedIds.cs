using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Publish;

/// <summary>
///     Whether the site in a web build's dist would have its queries refused: every operation id its bundle sends must be a
///     key of the persisted-operations.json beside it. From a CRLF checkout of that file the relay compiler writes ids with
///     a trailing \r.
/// </summary>
public static partial class PersistedIds
{
    public const string MapFile = "persisted-operations.json";

    /// <summary>Null when the site would not be refused.</summary>
    public static string? Problem(IFiles files, string dist)
    {
        ArgumentNullException.ThrowIfNull(files);
        HashSet<string> map;
        try
        {
            using var json = JsonDocument.Parse(files.Read(Path.Combine(dist, MapFile)));
            map = [.. json.RootElement.EnumerateObject().Select(p => p.Name)];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return $"the web build's {MapFile} in {dist} is no JSON object ({e.Message})";
        }

        var ids = FileTree.Files(files, dist)
            .Where(f => f.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => IdPattern().Matches(Encoding.UTF8.GetString(files.Read(f))).Select(m => m.Groups["id"].Value))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        if (ids.Count == 0)
            return $"the web build's bundle in {dist} sends no persisted operation id (id:\"<sha256>\"): the check cannot run";
        var unknown = ids.Where(id => !map.Contains(id)).ToList();
        if (unknown.Count == 0)
            return null;
        var crlf = unknown[0].EndsWith(@"\r", StringComparison.Ordinal)
            ? @" - a CRLF checkout of web\apps\web\persisted-operations.json (core.autocrlf true): check it out with LF, then build again"
            : "";
        return string.Create(CultureInfo.InvariantCulture,
            $"the web build's bundle sends {unknown.Count} operation id(s) its {MapFile} does not hold ({unknown[0]}): the hub would refuse those queries{crlf}");
    }

    // an id as vite minifies a relay artifact: id:`<sha256>` with up to 8 trailing characters (a CRLF checkout's \r)
    [GeneratedRegex("id:[`\"'](?<id>[0-9a-f]{64}[^`\"']{0,8})[`\"']", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, 1000)]
    private static partial Regex IdPattern();
}
