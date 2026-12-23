using System.Globalization;
using System.Text.Json.Nodes;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Upgrade;

/// <summary>
///     Skips the data restore when the registration read at the start rules out that the new build ran since the snapshot.
///     A journal already marked restored repeats its count: the previous build may have accepted writes that a second
///     restore would set aside.
/// </summary>
public static class RestoreGuard
{
    /// <summary>Empty when the data must be restored.</summary>
    public static IReadOnlyList<string> Skip(IFiles files, string journal, HubRegistration previous, HubRegistration? registered,
        string leaf)
    {
        ArgumentNullException.ThrowIfNull(previous);
        if (registered is null || !string.Equals(registered.BinPath, previous.BinPath, StringComparison.OrdinalIgnoreCase))
            return [];
        var entry = SwapJournalFile.TryRead(files, journal);
        var next = entry is null ? null : SwapJournalFile.Registration(entry, "next")?.BinPath;
        var neverNew = next is not null && !string.Equals(next, previous.BinPath, StringComparison.OrdinalIgnoreCase);
        if (!neverNew && !registered.SameAs(previous))
            return [];
        if (entry is null || SwapJournalFile.Field(entry, "restored") is not { } restored)
            return ["the new registration never ran: the database is as the previous build left it, not restored"];
        return Repeat(entry, restored, leaf);
    }

    private static List<string> Repeat(JsonObject entry, JsonNode restored, string leaf)
    {
        var at = restored is JsonValue v && v.TryGetValue<string>(out var text) &&
                 DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when)
            ? when.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC"
            : restored.ToJsonString();
        var accepted = SwapJournalFile.Field(entry, "accepted") as JsonObject;
        var n = accepted is null ? null : SwapJournalFile.Field(accepted, "n")?.ToString();
        var first = Number(accepted, "a");
        var last = Number(accepted, "b");
        List<string> lines = [$"the database was put back at {at}; {AcceptedText.Count(n, first, last)} (from the journal)"];
        var dirs = accepted is null
            ? []
            : (SwapJournalFile.Field(accepted, "dirs") as JsonArray ?? []).Select(d => d?.ToString() ?? "").Where(d => d.Length > 0).ToList();
        if (long.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > 0 && dirs.Count > 0)
            lines.Add(AcceptedText.Alarm(dirs, leaf));
        return lines;
    }

    private static long Number(JsonObject? accepted, string name)
    {
        return accepted is not null && SwapJournalFile.Field(accepted, name) is JsonValue value &&
               long.TryParse(value.ToString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
            ? number
            : 0;
    }
}
