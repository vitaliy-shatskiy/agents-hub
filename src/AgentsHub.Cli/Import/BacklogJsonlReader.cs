using System.Text.Json;

namespace AgentsHub.Cli.Import;

/// <summary>One line of <c>backlog.jsonl</c>; <see cref="Line" /> is its 1-based line number in the file.</summary>
public sealed record BacklogRow(
    int Line,
    int? Id,
    string Status,
    string? Item,
    string? Context,
    string? Size,
    string? Closed,
    string? Archived,
    string? Where,
    IReadOnlyList<string>? Lead,
    bool? Struck);

/// <summary>
///     Reads <c>backlog.jsonl</c> strictly: every non-blank line is a JSON object of the known keys with their declared
///     types; <c>status</c> is required.
/// </summary>
public static class BacklogJsonlReader
{
    /// <exception cref="InvalidDataException">The first line that breaks the shape, naming the line and the key.</exception>
    public static IReadOnlyList<BacklogRow> Read(string path)
    {
        var rows = new List<BacklogRow>();
        var line = 0;
        foreach (var text in File.ReadLines(path))
        {
            line++;
            if (!string.IsNullOrWhiteSpace(text))
                rows.Add(Parse(text, line));
        }

        return rows;
    }

    private static BacklogRow Parse(string text, int line)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"line {line}: not JSON: {ex.Message}", ex);
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"line {line}: not a JSON object");
            int? id = null;
            string? status = null,
                item = null,
                context = null,
                size = null,
                closed = null,
                archived = null,
                where = null;
            List<string>? lead = null;
            bool? struck = null;
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                var v = p.Value;
                switch (p.Name)
                {
                    case "id":
                        id = v.ValueKind switch
                        {
                            JsonValueKind.Null => null,
                            JsonValueKind.Number when v.TryGetInt32(out var n) => n,
                            _ => throw Bad(line, p.Name, "an integer or null", v)
                        };
                        break;
                    case "status": status = Text(line, p); break;
                    case "item": item = Text(line, p); break;
                    case "context": context = Text(line, p); break;
                    case "size": size = Text(line, p); break;
                    case "closed": closed = Text(line, p); break;
                    case "archived": archived = Text(line, p); break;
                    case "where": where = Text(line, p); break;
                    case "lead":
                        if (v.ValueKind != JsonValueKind.Array ||
                            v.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.String))
                            throw Bad(line, p.Name, "an array of strings", v);
                        lead = [.. v.EnumerateArray().Select(e => e.GetString()!)];
                        break;
                    case "struck":
                        struck = v.ValueKind switch
                        {
                            JsonValueKind.True => true,
                            JsonValueKind.False => false,
                            _ => throw Bad(line, p.Name, "a boolean", v)
                        };
                        break;
                    default:
                        throw new InvalidDataException($"line {line}: unknown key '{p.Name}'");
                }
            }

            return new BacklogRow(line, id,
                status ?? throw new InvalidDataException($"line {line}: key 'status' is missing"), item, context, size,
                closed, archived, where, lead, struck);
        }
    }

    private static string Text(int line, JsonProperty p)
    {
        return p.Value.ValueKind == JsonValueKind.String
            ? p.Value.GetString()!
            : throw Bad(line, p.Name, "a string", p.Value);
    }

    private static InvalidDataException Bad(int line, string key, string expected, JsonElement v)
    {
        return new InvalidDataException(
            $"line {line}: key '{key}' must be {expected}, not {v.ValueKind.ToString().ToLowerInvariant()}");
    }
}