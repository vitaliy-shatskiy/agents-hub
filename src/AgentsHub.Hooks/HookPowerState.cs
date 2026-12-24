using System.Globalization;
using System.Text.Json;

namespace AgentsHub.Hooks;

/// <summary>
///     The power state of a hook run's journal row, read from the power-mode flag file
///     <see cref="FlagVariable" /> names: <c>eco</c> while its mode is eco or emergency and not past its <c>until</c>,
///     else <c>battery</c> while its <c>battery.mains</c> is false, else <c>mains</c>; no file = <c>mains</c>, a flag
///     that cannot be read = <c>unknown</c>. Variable unset = <c>unknown</c>, never a guessed path.
/// </summary>
public static class HookPowerState
{
    public const string FlagVariable = "AGHUB_POWER_FLAG";
    public const string Mains = "mains", Eco = "eco", Battery = "battery", Unknown = "unknown";

    /// <summary>The flag's path for <paramref name="env" />; null when <see cref="FlagVariable" /> is not set.</summary>
    public static string? FlagPath(Func<string, string?> env)
    {
        ArgumentNullException.ThrowIfNull(env);
        return env(FlagVariable) is { Length: > 0 } path ? path : null;
    }

    /// <summary>The state at <paramref name="nowUtc" />.</summary>
    public static string Read(Func<string, string?> env, DateTime nowUtc)
    {
        if (FlagPath(env) is not { } path)
            return Unknown;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(stream);
            return Of(doc.RootElement, nowUtc);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Mains;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return Unknown;
        }
    }

    private static string Of(JsonElement flag, DateTime nowUtc)
    {
        if (flag.ValueKind != JsonValueKind.Object)
            return Unknown;
        var mode = flag.TryGetProperty("mode", out var m) && m.ValueKind == JsonValueKind.String
            ? m.GetString()
            : null;
        var ended = flag.TryGetProperty("until", out var u) && u.ValueKind == JsonValueKind.String &&
                    DateTimeOffset.TryParse(u.GetString(), CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out var until) && until.UtcDateTime <= nowUtc;
        if (!ended && (string.Equals(mode, "eco", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(mode, "emergency", StringComparison.OrdinalIgnoreCase)))
            return Eco;
        return flag.TryGetProperty("battery", out var b) && b.ValueKind == JsonValueKind.Object &&
               b.TryGetProperty("mains", out var mains) && mains.ValueKind == JsonValueKind.False
            ? Battery
            : Mains;
    }
}
