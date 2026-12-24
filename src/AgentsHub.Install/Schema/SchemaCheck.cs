namespace AgentsHub.Install.Schema;

/// <summary>
///     The swap's schema check: the live database after the swap must have the schema of the preflight's migrated copy, and
///     the migration from the backup to that copy may only add (tables, indexes, views, NULL-able or defaulted columns).
///     Allowing the schema change accepts both, saying so.
/// </summary>
public static class SchemaCheck
{
    private const string Allow = "-AllowSchemaChange";
    private const string PutBack = "the stopped snapshot is put back";

    /// <summary>Without an expected schema it is refused, never a pass.</summary>
    public static SchemaCheckOutcome Check(SchemaSnapshot? expected, SchemaSnapshot after, SchemaSnapshot before, bool allowSchemaChange)
    {
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(before);
        if (expected is null)
            return new SchemaCheckRefused("no schema of the preflight's migrated copy: the swap's schema cannot be checked");

        // a migration that drops an index, rebuilds a table without a column or changes a trigger does it to both copies alike,
        // and a rebuild that did not copy every row leaves fewer rows
        IReadOnlyList<string> migrated = [.. SchemaComparison.Compare(before, expected), .. RowGuard.Compare(before, expected)];
        var altered = migrated.Select(line => Alteration(line, expected, before)).OfType<string>().ToList();
        var alters = altered.Count > 0 ? " or alters" : "";
        var what = migrated.Count == 0 ? "nothing migrated" : $"{migrated.Count} item(s) the migration adds{alters}: {string.Join("; ", migrated)}";
        if (altered.Count > 0 && !allowSchemaChange)
            return new SchemaCheckRefused($"the migration changes or removes schema objects or rows: {string.Join("; ", altered)} ({Allow} accepts it; {PutBack})");

        var difference = SchemaComparison.Compare(expected, after, exact: true);
        var accepted = altered.Count > 0 ? $", alterations accepted ({Allow})" : "";
        if (difference.Count == 0)
            return new SchemaCheckPassed($"schema: as the preflight's migrated copy ({what}{accepted})");
        return allowSchemaChange
            ? new SchemaCheckPassed($"schema: differs from the preflight's migrated copy, accepted ({Allow}): {string.Join("; ", difference)} ({what})")
            : new SchemaCheckRefused($"the schema differs from the preflight's migrated copy: {string.Join("; ", difference)} ({Allow} accepts it; {PutBack})");
    }

    // anything but an addition alters, and so do additions that change how an existing table behaves: a new trigger,
    // and a UNIQUE index on a table of the backup (its rows may now be refused)
    private static string? Alteration(string line, SchemaSnapshot expected, SchemaSnapshot before)
    {
        const string Added = "added: ";
        if (!line.StartsWith(Added, StringComparison.Ordinal))
            return line;
        var key = line[Added.Length..];
        if (key.StartsWith("trigger ", StringComparison.OrdinalIgnoreCase))
            return $"{line} (a new trigger on existing data)";
        if (!key.StartsWith("index ", StringComparison.OrdinalIgnoreCase) || !expected.Entries.TryGetValue(key, out var index))
            return null;
        var unique = SchemaPatterns.UniqueIndexOn().Match(index.Sql);
        return unique.Success && before.Contains($"table {unique.Groups["table"].Value}")
            ? $"{line} (a UNIQUE index on the existing table {unique.Groups["table"].Value})"
            : null;
    }
}
