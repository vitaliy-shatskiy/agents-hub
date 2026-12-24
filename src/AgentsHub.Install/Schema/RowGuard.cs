namespace AgentsHub.Install.Schema;

/// <summary>
///     A table of the backup with fewer rows in the preflight's copy means a migration lost rows. Derived tables are left out.
/// </summary>
public static class RowGuard
{
    /// <summary>SQLite's own tables: an EF rebuild of an emptied AUTOINCREMENT table drops its sqlite_sequence row.</summary>
    public static readonly IReadOnlyList<string> DerivedPrefixes = ["sqlite_"];

    /// <summary>
    ///     FTS5 shadow tables, which a 'rebuild', the sync triggers and automerge rewrite into fewer rows. Never _content:
    ///     without content= it holds the indexed text itself, and with content= FTS5 makes none, so such a table is data.
    /// </summary>
    public static readonly IReadOnlyList<string> Fts5ShadowSuffixes = ["_data", "_idx", "_docsize", "_config"];

    /// <summary>A table missing from <paramref name="after" /> is left to the schema comparison.</summary>
    public static IReadOnlyList<string> Compare(SchemaSnapshot before, SchemaSnapshot after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var derived = Fts5Tables(before)
            .SelectMany(v => Fts5ShadowSuffixes.Select(s => v + s))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lines = new List<string>();
        foreach (var (key, entry) in before.Entries)
        {
            var name = key[(key.IndexOf(' ', StringComparison.Ordinal) + 1)..];
            if (DerivedPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) || derived.Contains(name))
                continue;
            if (entry is TableEntry b && after.Entries.GetValueOrDefault(key) is TableEntry a && a.Rows < b.Rows)
                lines.Add($"changed: {key} (rows {b.Rows} -> {a.Rows})");
        }

        return lines;
    }

    private static IEnumerable<string> Fts5Tables(SchemaSnapshot snapshot)
    {
        return snapshot.Entries
            .Where(e => e.Key.StartsWith("table ", StringComparison.Ordinal) && e.Value is SqlEntry && SchemaPatterns.Fts5Table().IsMatch(SqlText.Mask(e.Value.Sql)))
            .Select(e => e.Key["table ".Length..]);
    }
}
