using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentsHub.Hooks;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     The swap journal's file and its commit mark. Its state is never judged here: <see cref="SwapJournal.Read" /> is the
///     one reader of that.
/// </summary>
public static class SwapJournalFile
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static string JournalPath(string binDir)
    {
        return Path.Join(Path.TrimEndingDirectorySeparator(Path.GetFullPath(binDir)), SwapJournal.FileName);
    }

    /// <summary>Holds the journal's id, so a mark an earlier swap left never finishes a later one.</summary>
    public static string MarkPath(string binDir)
    {
        return JournalPath(binDir) + ".finished";
    }

    public static JsonObject New(string id, DateTimeOffset startedUtc, HubRegistration previous, HubRegistration next)
    {
        return new JsonObject
        {
            ["id"] = id,
            ["startedUtc"] = startedUtc.UtcDateTime.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            ["previous"] = ToJson(previous),
            ["next"] = ToJson(next),
        };
    }

    public static Task WriteAsync(InstallMachine machine, string path, JsonObject entry, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(machine);
        var bytes = Encoding.UTF8.GetBytes(entry.ToJsonString(Indented));
        return SharingRetry.RunAsync(() => machine.Files.WriteAtomic(path, bytes), machine.Time, ct);
    }

    /// <summary>Parsed leniently (<see cref="SwapJournal.ParseLenient" />); null when it cannot be read.</summary>
    public static JsonObject? TryRead(IFiles files, string path)
    {
        ArgumentNullException.ThrowIfNull(files);
        try
        {
            return SwapJournal.ParseLenient(Encoding.UTF8.GetString(files.Read(path)));
        }
        catch (Exception e) when (e is JsonException || PortFailure.Is(e))
        {
            return null;
        }
    }

    /// <summary>Matched in any case; null when absent.</summary>
    public static JsonNode? Field(JsonObject entry, string name)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.FirstOrDefault(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
    }

    public static string? Text(JsonObject entry, string name)
    {
        return Field(entry, name) is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    }

    /// <summary><c>previous</c> or <c>next</c>; null when it names no image.</summary>
    public static HubRegistration? Registration(JsonObject entry, string name)
    {
        if (Field(entry, name) is not JsonObject reg || Text(reg, "BinPath") is not { Length: > 0 } binPath)
            return null;
        IReadOnlyList<string> environment = Field(reg, "Environment") switch
        {
            JsonArray lines => [.. lines.OfType<JsonValue>().Select(l => l.TryGetValue<string>(out var s) ? s : "").Where(s => s.Length > 0)],
            JsonValue line when line.TryGetValue<string>(out var s) && s.Length > 0 => [s],
            _ => [],
        };
        return new HubRegistration(binPath, environment, Text(reg, "Dir"));
    }

    public static Task WriteMarkAsync(InstallMachine machine, string binDir, string id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(machine);
        var bytes = Encoding.ASCII.GetBytes(id);
        return SharingRetry.RunAsync(() => machine.Files.WriteAtomic(MarkPath(binDir), bytes), machine.Time, ct);
    }

    /// <summary>
    ///     The mark goes only once the journal is gone, or a journal left behind would read as a cut swap. A file that stays is
    ///     a warning line: the swap stands and the next run removes it.
    /// </summary>
    public static IReadOnlyList<string> Remove(IFiles files, string binDir)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach (var file in new[] { JournalPath(binDir), MarkPath(binDir) })
        {
            try
            {
                if (files.Stat(file) is not null)
                    files.Delete(file);
            }
            catch (Exception e) when (StepFailure.Is(e))
            {
                return
                [
                    $"warning: {file} could not be deleted ({StepFailure.Message(e)}); the swap is committed and marked finished - the next run removes it",
                ];
            }
        }

        return [];
    }

    private static JsonObject ToJson(HubRegistration registration)
    {
        return new JsonObject
        {
            ["BinPath"] = registration.BinPath,
            ["Environment"] = new JsonArray([.. registration.Environment.Select(l => (JsonNode?)JsonValue.Create(l))]),
            ["Dir"] = registration.Dir,
        };
    }
}
