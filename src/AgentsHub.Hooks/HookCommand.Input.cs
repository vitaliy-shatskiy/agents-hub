using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AgentsHub.Hooks;

// The event on stdin: read within the budget, parsed into a HookInput, a cut event as far as it was kept.
public static partial class HookCommand
{
    /// <summary>
    ///     The event's <c>session_id</c>, <c>cwd</c> and the optional fields the hooks read; null when stdin is not such an
    ///     event or does not arrive in time. At most <see cref="MaxInput" /> bytes are kept: an event within that must be one
    ///     whole JSON object, a longer one is read as far as it was kept.
    /// </summary>
    private static async Task<HookInput?> ReadInputAsync(Stream stdin, CancellationToken ct)
    {
        using var kept = new MemoryStream();
        var whole = true;
        var chunk = new byte[16 * 1024];
        try
        {
            while (true)
            {
                // WaitAsync: a console read may ignore the token.
                var read = await stdin.ReadAsync(chunk, ct).AsTask().WaitAsync(ct).ConfigureAwait(false);
                if (read == 0)
                    break;
                var room = Math.Min(read, MaxInput - (int)kept.Length);
                await kept.WriteAsync(chunk.AsMemory(0, room), ct).ConfigureAwait(false);
                whole &= room == read;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return null;
        }

        try
        {
            return ParseInput(kept.GetBuffer().AsSpan(0, (int)kept.Length), whole);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    ///     The event in <paramref name="json" />; when it is not <paramref name="whole" />, the fields that came before
    ///     the cut.
    /// </summary>
    /// <exception cref="JsonException">The text is not JSON.</exception>
    public static HookInput? ParseInput(ReadOnlySpan<byte> json, bool whole)
    {
        var reader = new Utf8JsonReader(json, whole, default);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            return null;
        var fields = new InputFields();
        // a Read or TrySkip that answers false has reached the cut
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            if (!ReadProperty(ref reader, json, whole, fields))
                break;

        // a whole event ends here: anything after its object is not JSON
        if (whole && reader.TokenType == JsonTokenType.EndObject && reader.CurrentDepth == 0)
            reader.Read();
        return fields.ToInput(whole);
    }

    /// <summary>
    ///     Reads the value of the property <paramref name="reader" /> stands on into <paramref name="fields" />; false when the
    ///     cut falls in it, so nothing after it is read.
    /// </summary>
    private static bool ReadProperty(ref Utf8JsonReader reader, ReadOnlySpan<byte> json, bool whole, InputFields fields)
    {
        var name = reader.GetString();
        if (!reader.Read())
        {
            // The cut falls inside this value: a prompt keeps the start, which still shows whether anyone typed it.
            if (string.Equals(name, PromptField, StringComparison.Ordinal) && !whole)
                fields.Prompt = CutStringStart(json[(int)reader.BytesConsumed..]);
            return false;
        }

        if (string.Equals(name, "tool_input", StringComparison.Ordinal) && reader.TokenType == JsonTokenType.StartObject)
        {
            fields.Governed = new Dictionary<string, string>(StringComparer.Ordinal);
            return ReadToolInput(ref reader, fields.Governed, fields);
        }

        if (reader.TokenType != JsonTokenType.String)
            return reader.TrySkip();
        fields.Take(name, ref reader);
        return true;
    }

    /// <summary>
    ///     Reads the <c>tool_input</c> object <paramref name="reader" /> stands on into <paramref name="governed" /> and the
    ///     touched file into <paramref name="fields" />; false when the cut falls inside it.
    /// </summary>
    private static bool ReadToolInput(ref Utf8JsonReader reader, Dictionary<string, string> governed,
        InputFields fields)
    {
        var cut = false;
        while (!cut && reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var inner = reader.GetString();
            if (!reader.Read())
            {
                cut = true;
            }
            else if (reader.TokenType == JsonTokenType.String && inner is not null && GovernedNames.Contains(inner))
            {
                KeepGoverned(ref reader, inner, governed, fields);
            }
            else
            {
                cut = !reader.TrySkip();
            }
        }

        return !cut && reader.TokenType == JsonTokenType.EndObject;
    }

    /// <summary>
    ///     Keeps the string value of the governed field <paramref name="name" />; a lone surrogate escape decodes to
    ///     U+FFFD rather than throw. The file field is also the touched file.
    /// </summary>
    private static void KeepGoverned(ref Utf8JsonReader reader, string name, Dictionary<string, string> governed,
        InputFields fields)
    {
        var value = reader.ValueIsEscaped ? Unescape(reader.ValueSpan, false) : reader.GetString();
        if (value is not null)
            governed[name] = value;
        if (string.Equals(name, FilePathField, StringComparison.Ordinal))
            fields.File = value;
    }

    /// <summary>
    ///     The governed fields of <paramref name="tool" /> that the event holds, one per line, at most
    ///     <see cref="MaxToolInput" />
    ///     characters.
    /// </summary>
    private static string GovernedArguments(string? tool, Dictionary<string, string> fields)
    {
        var arguments = new StringBuilder();
        if (tool is null || !GovernedFields.TryGetValue(tool, out var names))
            return "";
        foreach (var name in names)
        {
            if (!fields.TryGetValue(name, out var value) || arguments.Length >= MaxToolInput)
                continue;
            if (arguments.Length > 0)
                arguments.Append('\n');
            arguments.Append(value.AsSpan(0, Math.Min(value.Length, Math.Max(0, MaxToolInput - arguments.Length))));
        }

        return arguments.ToString();
    }

    /// <summary>
    ///     The decoded start of the string value that opens <paramref name="rest" /> (the text after the property name) and
    ///     runs past the end of the kept bytes, at most <see cref="MaxCutBytes" /> of it (<see cref="Unescape" />). Null when
    ///     <paramref name="rest" /> does not open a string.
    /// </summary>
    private static string? CutStringStart(ReadOnlySpan<byte> rest)
    {
        var i = 0;
        while (i < rest.Length && rest[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)':')
            i++;
        if (i >= rest.Length || rest[i] != (byte)'"')
            return null;
        var raw = rest[(i + 1)..];
        return Unescape(raw[..Math.Min(raw.Length, MaxCutBytes)], true);
    }

    /// <summary>
    ///     The string whose escaped JSON text, without the opening quote, opens <paramref name="body" /> and ends at an
    ///     unescaped quote or at its end. A surrogate escape without its pair decodes to U+FFFD, so a prompt with a broken
    ///     emoji is still classified. A <paramref name="cut" /> body ends before a split escape, surrogate pair or UTF-8
    ///     sequence. Null only for bytes that are not UTF-8 or an escape that is not JSON.
    /// </summary>
    private static string? Unescape(ReadOnlySpan<byte> body, bool cut)
    {
        // a replacement is as long as the escape it replaces
        var quoted = new byte[body.Length + 2];
        var n = 0;
        quoted[n++] = (byte)'"';
        for (var p = 0; p < body.Length && body[p] != (byte)'"';)
        {
            var (step, lone) = StepAt(body, p, cut);
            if (step == 0 || p + step > body.Length)
                break;
            (lone ? "\\uFFFD"u8 : body.Slice(p, step)).CopyTo(quoted.AsSpan(n));
            n += step;
            p += step;
        }

        quoted[n++] = (byte)'"';
        return Decode(quoted.AsSpan(0, n));
    }

    /// <summary>
    ///     The bytes the char at <paramref name="p" /> of <paramref name="body" /> takes (an escape, a UTF-8 sequence, an
    ///     escaped surrogate pair) and whether it is an escaped surrogate that forms no pair; step 0 when a
    ///     <paramref name="cut" /> body must end before it (<see cref="Unescape" />).
    /// </summary>
    private static (int Step, bool Lone) StepAt(ReadOnlySpan<byte> body, int p, bool cut)
    {
        var b = body[p];
        if (b != (byte)'\\')
            return (Utf8Length(b), false);
        if (p + 1 >= body.Length || body[p + 1] != (byte)'u')
            return (2, false);
        if (p + 6 > body.Length || EscapedUnit(body[p..]) is not { } unit)
            return (6, false);
        if (!char.IsHighSurrogate(unit))
            return (6, char.IsLowSurrogate(unit));
        if (p + 12 <= body.Length && EscapedUnit(body[(p + 6)..]) is { } next && char.IsLowSurrogate(next))
            return (12, false);
        if (cut && p + 12 > body.Length && (p + 6 == body.Length || body[p + 6] == (byte)'\\'))
            return (0, false);
        return (6, true);
    }

    /// <summary>The bytes of the UTF-8 sequence its first byte <paramref name="b" /> opens.</summary>
    private static int Utf8Length(byte b)
    {
        return b switch
        {
            < 0x80 => 1,
            >= 0xF0 => 4,
            >= 0xE0 => 3,
            _ => 2
        };
    }

    /// <summary>The string a quoted JSON string decodes to; null for bytes that are not UTF-8 or a <c>\u</c> without four hex digits.</summary>
    private static string? Decode(ReadOnlySpan<byte> quoted)
    {
        try
        {
            var reader = new Utf8JsonReader(quoted);
            return reader.Read() ? reader.GetString() : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Bytes that are not UTF-8 or a \u without four hex digits: no start to classify.
            return null;
        }
    }

    /// <summary>The UTF-16 unit of the <c>\uXXXX</c> escape that opens <paramref name="text" />; null when it opens none.</summary>
    private static char? EscapedUnit(ReadOnlySpan<byte> text)
    {
        return text.Length >= 6 && text[0] == (byte)'\\' && text[1] == (byte)'u'
               && ushort.TryParse(text.Slice(2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture,
                   out var unit)
            ? (char)unit
            : null;
    }
}
