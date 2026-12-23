using System.Globalization;
using System.Text.Json;

namespace AgentsHub.Search.Embeddings;

/// <summary>
/// The embedding pause (D97) read from the power-mode flag file: JSON <c>{"mode", "since", "until", "source"}</c>, only <c>mode</c> required,
/// times as ISO 8601 text or Unix time (milliseconds from 1e11 up). Only <c>emergency</c> pauses; a mode past its <c>until</c> reads normal.
/// </summary>
/// <remarks>
/// No file = normal. A file that cannot be read or parsed pauses (fail closed), logged once per streak.
/// </remarks>
public sealed class FlagEcoSignal(string flagPath, TimeProvider time, Action<string> log) : IEcoSignal
{
    private bool _complained;

    // emergency, or null = the state is unknown (the hub cannot tell emergency apart): paused; eco and normal run
    public bool Paused => State is null or { Mode: "emergency" };

    /// <summary>Read now; a mode past its end reads normal.</summary>
    public EcoState? State
    {
        get
        {
            try
            {
                using var stream = new FileStream(flagPath, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                using var doc = JsonDocument.Parse(stream);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !TryGet(root, "mode", out var mode) ||
                    mode.ValueKind != JsonValueKind.String)
                    return Complain("no mode in the flag");
                var end = TryGet(root, "until", out var until) ? Instant(until) : null;
                if (end is { } at && time.GetUtcNow() >= at)
                    return Healthy(new EcoState("normal", null));
                var start = TryGet(root, "since", out var since) ? Instant(since) : null;
                return Healthy(mode.GetString()!.Trim().ToUpperInvariant() switch
                {
                    "ECO" => new EcoState("eco", end, start),
                    "EMERGENCY" => new EcoState("emergency", end, start),
                    _ => new EcoState("normal", null)
                });
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return Healthy(new EcoState("normal", null));
            }
            catch (UnauthorizedAccessException ex)
            {
                return Complain($"not accessible to this account: {ex.Message}");
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                return Complain(ex.Message);
            }
        }
    }

    /// <summary>A text date or a Unix time number; null when it is neither.</summary>
    private static DateTimeOffset? Instant(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String)
            return DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var at)
                ? at
                : null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var n) || double.IsNaN(n) || n < 0 ||
            n > 253402300799999d)
            return null;
        return n >= 1e11
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)n)
            : DateTimeOffset.FromUnixTimeSeconds((long)n);
    }

    private static bool TryGet(JsonElement o, string name, out JsonElement value)
    {
        foreach (var p in o.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = p.Value;
                return true;
            }

        value = default;
        return false;
    }

    private EcoState Healthy(EcoState state)
    {
        _complained = false;
        return state;
    }

    private EcoState? Complain(string why)
    {
        if (!_complained)
            log($"power-mode flag {flagPath} unreadable ({why}): embedding is paused until it reads");
        _complained = true;
        return null;
    }
}