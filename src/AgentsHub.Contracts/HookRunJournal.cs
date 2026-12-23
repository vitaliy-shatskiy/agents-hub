using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AgentsHub.Contracts;

/// <summary>
///     The live hook journal in <c>%LOCALAPPDATA%\AgentsHub\hook-journal</c> (<see cref="PathUnder" />): one JSON line
///     per hook run, one file a month, appended and pruned by every hook process, read by <c>aghub perf</c> and the hub's
///     <c>hook-perf</c> job. The installer grants the hub account read on the directory.
/// </summary>
public static class HookRunJournal
{
    /// <summary>The journal's name: its month files sit beside it as <c>hook-runs-YYYY-MM.jsonl</c>; no file has this name.</summary>
    public const string FileName = "hook-runs.jsonl";

    /// <summary>The journal's own directory under <c>%LOCALAPPDATA%\AgentsHub</c>; the hook makes it when missing.</summary>
    public const string DirectoryName = "hook-journal";

    /// <summary>The first write of a month deletes the month files older than this many months before it.</summary>
    public const int KeepMonths = 3;

    private const string MonthFormat = "yyyy-MM";

    /// <summary>The most a reader looks back: the weekly job's week and the four weeks before it.</summary>
    public static readonly TimeSpan LookBack = TimeSpan.FromDays(35);

    private static readonly string Stem = Path.GetFileNameWithoutExtension(FileName) + "-";
    private static readonly string Extension = Path.GetExtension(FileName);

    /// <summary>The journal's path under the user's <paramref name="localAppData" />: the name its month files go by.</summary>
    public static string PathUnder(string localAppData)
    {
        return Path.Combine(localAppData, "AgentsHub", DirectoryName, FileName);
    }

    /// <summary>The file of the month of <paramref name="at" /> (UTC) beside <paramref name="journal" />.</summary>
    public static string MonthFile(string journal, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(journal);
        return Path.Combine(Path.GetDirectoryName(journal) ?? "",
            Stem + at.ToString(MonthFormat, CultureInfo.InvariantCulture) + Extension);
    }

    /// <summary>The first instant (UTC) of the month a month file holds; null for any other file name.</summary>
    public static DateTime? MonthOf(string file)
    {
        var name = Path.GetFileName(file);
        return name.Length == Stem.Length + MonthFormat.Length + Extension.Length &&
               name.StartsWith(Stem, StringComparison.OrdinalIgnoreCase) &&
               name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) &&
               DateTime.TryParseExact(name.AsSpan(Stem.Length, MonthFormat.Length), MonthFormat,
                   CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                   out var month)
            ? DateTime.SpecifyKind(month, DateTimeKind.Utc)
            : null;
    }

    /// <summary>
    ///     The runs of the month files that cover <paramref name="since" /> (no further back than <see cref="LookBack" />)
    ///     to <paramref name="now" />, rows of those months before <paramref name="since" /> included; null when none of
    ///     those files exists (no data, never zero runs).
    /// </summary>
    /// <exception cref="IOException">A file exists but cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This account may not read it.</exception>
    public static HookRunRead? ReadRecent(string journal, DateTimeOffset since, DateTimeOffset now)
    {
        var from = (since < now - LookBack ? now - LookBack : since).UtcDateTime;
        var lines = new List<string>();
        var any = false;
        for (var month = new DateTime(from.Year, from.Month, 1, 0, 0, 0, DateTimeKind.Utc);
             month <= now.UtcDateTime;
             month = month.AddMonths(1))
        {
            if (ReadLines(MonthFile(journal, month)) is not { } file)
                continue;
            any = true;
            lines.AddRange(file);
        }

        return any ? Read(lines) : null;
    }

    /// <summary>A run at a machine load under this percent is a low-load run: the one a regression is judged on.</summary>
    public const double LowLoadPercent = 50;

    /// <summary>A hook run longer than this is a miss.</summary>
    public const double MissMs = 300;

    /// <summary>The run as its journal line, a newline at its end.</summary>
    public static byte[] Line(HookRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("at", run.At.ToString("O", CultureInfo.InvariantCulture));
            w.WriteString("verb", run.Verb);
            w.WriteNumber("ms", Math.Round(run.Ms));
            w.WriteNumber("runMs", Math.Round(run.RunMs));
            Number(w, "cpuMs", run.CpuMs is { } cpu ? Math.Round(cpu) : null);
            Number(w, "load", run.Load is { } load ? Math.Round(load, 1) : null);
            w.WriteString("power", run.Power);
            w.WriteBoolean("cut", run.Cut);
            w.WriteEndObject();
        }

        buffer.Write("\n"u8);
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>The run a journal line holds; null when the line is not one (a torn write, another format).</summary>
    public static HookRun? Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object ||
                !r.TryGetProperty("at", out var at) || at.ValueKind != JsonValueKind.String ||
                !at.TryGetDateTime(out var when) ||
                !r.TryGetProperty("verb", out var verb) || verb.ValueKind != JsonValueKind.String ||
                OptionalNumber(r, "ms") is not { } wall)
                return null;
            return new HookRun(when.ToUniversalTime(), verb.GetString() ?? "", wall,
                OptionalNumber(r, "runMs") ?? wall, OptionalNumber(r, "cpuMs"), OptionalNumber(r, "load"),
                r.TryGetProperty("power", out var p) && p.ValueKind == JsonValueKind.String
                    ? p.GetString() ?? HookRunStats.Unknown
                    : HookRunStats.Unknown,
                r.TryGetProperty("cut", out var c) && c.ValueKind == JsonValueKind.True);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The runs of <paramref name="lines" />; a line that is not one is counted, never thrown.</summary>
    public static HookRunRead Read(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var runs = new List<HookRun>();
        var malformed = 0;
        foreach (var line in lines)
        {
            if (line.Length == 0)
                continue;
            if (Parse(line) is { } run)
                runs.Add(run);
            else
                malformed++;
        }

        return new HookRunRead(runs, malformed);
    }

    /// <summary>
    ///     A JSON-lines file's lines, opened shared as hook processes append to it at any time; null when it does not
    ///     exist.
    /// </summary>
    public static IReadOnlyList<string>? ReadLines(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var lines = new List<string>();
            while (reader.ReadLine() is { } line)
                lines.Add(line);
            return lines;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static double? OptionalNumber(JsonElement o, string name)
    {
        return o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d)
            ? d
            : null;
    }

    private static void Number(Utf8JsonWriter w, string name, double? value)
    {
        if (value is { } v)
            w.WriteNumber(name, v);
        else
            w.WriteNull(name);
    }
}
