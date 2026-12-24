using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentsHub.Hooks;

/// <summary>
///     The upgrade's swap journal (<c>&lt;DataDir&gt;\bin\swap-journal.json</c> and its <c>.finished</c> mark), read the way
///     <c>aghub install</c> reads it, so session-start can say that a killed upgrade waits for its repair; both readers are
///     tested on the cases in tests\Fixtures\swap-journal-fixtures.json. Two file reads, no process.
/// </summary>
public static class SwapJournal
{
    public const string FileName = "swap-journal.json";

    /// <summary>What ConvertFrom-Json, the installer's parser, accepts besides strict JSON.</summary>
    private static readonly JsonDocumentOptions Lenient = new()
    { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>
    ///     The bin directory of the service the CLI in <paramref name="baseDirectory" /> belongs to: the hooks run
    ///     <c>&lt;DataDir&gt;\bin\current\cli\aghub.exe</c>. Null when there is no directory two levels up.
    /// </summary>
    public static string? BinDirOf(string baseDirectory)
    {
        return Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(baseDirectory)) is { } version
            ? Path.GetDirectoryName(version)
            : null;
    }

    /// <summary>
    ///     The journal's state in <paramref name="binDir" />; never throws for an unreadable file. An unreadable mark is
    ///     <see cref="SwapJournalState.Unreadable" /> here, where the installer's reader throws.
    /// </summary>
    public static SwapJournalState Read(string binDir)
    {
        var journal = Path.Combine(binDir, FileName);
        if (!File.Exists(journal))
            return SwapJournalState.None;
        try
        {
            var id = Id(ReadShared(journal));
            var mark = journal + ".finished";
            // An empty mark (a run cut while writing it) is no mark: the swap is cut.
            return id is { Length: > 0 } && File.Exists(mark) &&
                   string.Equals(ReadShared(mark).Trim(), id, StringComparison.OrdinalIgnoreCase)
                ? SwapJournalState.Finished
                : SwapJournalState.Cut;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return SwapJournalState.Unreadable;
        }
    }

    /// <summary>Reads the whole file while letting the installer write or delete it: its delete must not fail on our read.</summary>
    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    ///     The text as ConvertFrom-Json, the installer's parser, reads it: NULs as blanks, comments and trailing commas
    ///     allowed. Null for blank text or JSON that is not an object; throws <see cref="JsonException" /> for text that is not
    ///     JSON. The installer's swap orders read the journal's fields through it.
    /// </summary>
    public static JsonObject? ParseLenient(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        text = Blanked(text);
        return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text, null, Lenient) as JsonObject;
    }

    /// <summary>
    ///     The journal's <c>id</c> as ConvertFrom-Json gives it: the property in any case; null for empty text, NULs only (it
    ///     reads NUL as whitespace), JSON that is not an object, or an id that is not a string. Throws
    ///     <see cref="JsonException" /> for
    ///     text that is not JSON.
    /// </summary>
    private static string? Id(string text)
    {
        text = Blanked(text);
        if (string.IsNullOrWhiteSpace(text))
            return null;
        using var doc = JsonDocument.Parse(text, Lenient);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            return null;
        // The first in any case, as ConvertFrom-Json takes it; none leaves an Undefined value.
        var id = doc.RootElement.EnumerateObject().FirstOrDefault(p => p.Name.Equals("id", StringComparison.OrdinalIgnoreCase)).Value;
        return id.ValueKind == JsonValueKind.String ? id.GetString() : null;
    }

    /// <summary>ConvertFrom-Json reads a NUL as whitespace.</summary>
    private static string Blanked(string text)
    {
        return text.Replace('\0', ' ');
    }

    /// <summary>
    ///     The one line a session start adds for the journal in <paramref name="binDir" />, with the elevated command that
    ///     repairs it: for a cut swap, or for a finished one while <paramref name="hubDown" /> (the open may not have
    ///     finished). Null for every other state, an unreadable journal included, and without a bin directory.
    ///     <c>--data-dir</c> is named when it is not the default <c>%ProgramData%\AgentsHub</c>.
    /// </summary>
    public static string? RepairLine(string? binDir, Func<string, string?> env, bool hubDown = false)
    {
        ArgumentNullException.ThrowIfNull(env);
        if (binDir is null)
            return null;
        (string What, string State)? said = Read(binDir) switch
        {
            SwapJournalState.Cut => ("an upgrade was cut inside its swap",
                "the hub may be down or on an unverified build"),
            SwapJournalState.Finished when hubDown => ("the hub is down and the last upgrade may not have reopened it",
                "its swap was committed"),
            _ => null
        };
        if (said is not (string what, string state))
            return null;
        var dataDir = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(binDir));
        var isDefault = env("ProgramData") is { Length: > 0 } programData
                        && string.Equals(Path.TrimEndingDirectorySeparator(Path.Combine(programData, "AgentsHub")),
                            dataDir, StringComparison.OrdinalIgnoreCase);
        var dataArgument = isDefault || dataDir is null ? "" : $" --data-dir \"{dataDir}\"";
        return
            $"hub: {what} ({Path.Combine(binDir, FileName)}): {state} - repair it in an elevated terminal at the Agents Hub checkout: aghub install{dataArgument} --apply";
    }
}