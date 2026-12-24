using System.Globalization;
using System.Text.Json;

namespace AgentsHub.Install.Settings;

/// <summary>
///     The JSON config file as <c>NAME=value</c> lines: sections become <c>NAME__CHILD</c>, list items <c>NAME__&lt;i&gt;</c>.
///     A key the installer owns or a <c>:</c> in a key is refused.
/// </summary>
public static class ConfigFile
{
    private static readonly JsonDocumentOptions Lenient = new()
    { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary><paramref name="file" /> only names the source in a refusal.</summary>
    public static ConfigFileLines Convert(string file, string text)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text, Lenient);
        }
        catch (JsonException ex)
        {
            return new ConfigLinesRefused($"{file} is not JSON: {ex.Message}");
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return new ConfigLinesRefused($"{file} is not a JSON object");
            var lines = new List<string>();
            Walk(doc.RootElement, "", lines);
            var refusal = lines.Select(l => Refusal(file, SettingLines.NameOf(l))).FirstOrDefault(r => r is not null);
            return refusal is null ? new ConfigLinesRead(lines) : new ConfigLinesRefused(refusal);
        }
    }

    private static void Walk(JsonElement node, string name, List<string> lines)
    {
        switch (node.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in node.EnumerateObject())
                    Walk(p.Value, name.Length == 0 ? p.Name : $"{name}__{p.Name}", lines);
                break;
            case JsonValueKind.Array:
                var i = 0;
                foreach (var item in node.EnumerateArray())
                    Walk(item, string.Create(CultureInfo.InvariantCulture, $"{name}__{i++}"), lines);
                break;
            case JsonValueKind.True or JsonValueKind.False:
                lines.Add($"{name}={(node.GetBoolean() ? "true" : "false")}");
                break;
            case JsonValueKind.Number:
                lines.Add($"{name}={Number(node)}");
                break;
            case JsonValueKind.String:
                lines.Add($"{name}={node.GetString()}");
                break;
            default:
                // null: no line
                break;
        }
    }

    private static string Number(JsonElement node)
    {
        var raw = node.GetRawText();
        return raw.Contains('e', StringComparison.OrdinalIgnoreCase)
            ? node.GetDouble().ToString(CultureInfo.InvariantCulture)
            : raw;
    }

    private static string? Refusal(string file, string name)
    {
        // .NET reads Site:X and Site__X as one key: a colon spelling would get past every check below
        if (name.Contains(':', StringComparison.Ordinal))
            return $"{file} sets {name}: write nested objects, not a ':' in a key name";
        if (string.Equals(name, "Hub", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Hub__", StringComparison.OrdinalIgnoreCase))
            return $"{file} sets {name}: the Hub keys are the installer's parameters";
        if (ManagedKeys.WriterOf(name) is { } writer)
            return $"{file} sets {name}: the installer writes it ({writer})";
        return HubSwitches.Names.Any(s => string.Equals(name, HubSwitches.Key(s), StringComparison.OrdinalIgnoreCase))
            ? $"{file} sets {name}: a switch is turned on with --enable, after the upgrade"
            : null;
    }
}
