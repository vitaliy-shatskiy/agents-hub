using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AgentsHub.Storage;

namespace AgentsHub.Graph;

/// <summary>
/// The one written form of node and edge attributes (D165): sorted keys, no whitespace, numbers as spelled and no
/// volatile key, so an unchanged push writes nothing.
/// </summary>
public static class AttrJson
{
    /// <summary>The cap of a node attribute row's canonical JSON, in UTF-8 bytes.</summary>
    public const int MaxNodeBytes = 64 * 1024;

    /// <summary>The cap of an edge's canonical attributes, in UTF-8 bytes.</summary>
    public const int MaxEdgeBytes = 4 * 1024;

    private static readonly JsonWriterOptions Compact = new()
    { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Indented = false, SkipValidation = true };

    /// <summary>
    ///     Keys that change without the thing changing (a probe's observation time): left out at every depth.
    /// </summary>
    public static IReadOnlySet<string> VolatileKeys { get; } =
        new HashSet<string>(StringComparer.Ordinal) { "observedAt" };

    /// <summary>The canonical form of json; of a repeated key the last value wins.</summary>
    /// <exception cref="RefusedException">Not a JSON object.</exception>
    public static string Canonical(string json)
    {
        return Encoding.UTF8.GetString(CanonicalUtf8(json).Span);
    }

    /// <summary>The canonical form, checked against a cap.</summary>
    /// <exception cref="RefusedException">Not a JSON object, or over maxBytes UTF-8 bytes.</exception>
    internal static string Capped(string json, int maxBytes, string what)
    {
        ReadOnlyMemory<byte> utf8;
        try
        {
            utf8 = CanonicalUtf8(json);
        }
        catch (RefusedException ex)
        {
            throw new RefusedException($"{what}: {ex.Message}");
        }

        return utf8.Length > maxBytes
            ? throw new RefusedException($"{what} are {utf8.Length} bytes of JSON, over the cap of {maxBytes}")
            : Encoding.UTF8.GetString(utf8.Span);
    }

    private static ReadOnlyMemory<byte> CanonicalUtf8(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new RefusedException($"attributes are a JSON object; this is not JSON ({ex.Message})");
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new RefusedException($"attributes are a JSON object, not a JSON {doc.RootElement.ValueKind}");
            var buffer = new ArrayBufferWriter<byte>(json.Length);
            using (var writer = new Utf8JsonWriter(buffer, Compact))
            {
                Write(writer, doc.RootElement);
            }

            return buffer.WrittenMemory;
        }
    }

    private static void Write(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                var fields = new SortedDictionary<string, JsonElement>(StringComparer.Ordinal);
                foreach (var p in value.EnumerateObject())
                    if (!VolatileKeys.Contains(p.Name))
                        fields[p.Name] = p.Value;
                writer.WriteStartObject();
                foreach (var (name, field) in fields)
                {
                    writer.WritePropertyName(name);
                    Write(writer, field);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray())
                    Write(writer, item);
                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(value.GetString());
                break;
            case JsonValueKind.Number:
                writer.WriteRawValue(value.GetRawText(), true); // as spelled: 1.50 stays 1.50
                break;
            default:
                value.WriteTo(writer);
                break;
        }
    }
}