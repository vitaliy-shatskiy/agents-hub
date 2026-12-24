namespace AgentsHub.Install.Schema;

/// <summary>The difference lines between two snapshots. Row counts are <see cref="RowGuard" />'s.</summary>
public static class SchemaComparison
{
    // compared as sets of lines
    private static readonly IReadOnlyList<KeyValuePair<string, Func<TableEntry, IReadOnlyList<string>>>> LineParts =
    [
        new("foreign key", t => t.ForeignKeys),
        new("constraint", t => t.Constraints),
        new("constraint index", t => t.Indexes),
    ];

    /// <summary>None when the same. A table is compared by its shape; <paramref name="exact" /> also compares its CREATE text.</summary>
    public static IReadOnlyList<string> Compare(SchemaSnapshot before, SchemaSnapshot after, bool exact = false)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var lines = new List<string>();
        foreach (var (key, a) in after.Entries)
        {
            if (!before.Entries.TryGetValue(key, out var b))
            {
                lines.Add($"added: {key}");
                continue;
            }

            if (b is not TableEntry bt || a is not TableEntry at)
            {
                if (!string.Equals(b.Sql, a.Sql, StringComparison.Ordinal))
                    lines.Add($"changed: {key}");
                continue;
            }

            var shape = TableShape(key["table ".Length..], bt, at);
            if (shape.Count > 0)
                lines.AddRange(shape);
            else if (exact && !string.Equals(bt.Sql, at.Sql, StringComparison.Ordinal))
                lines.Add($"changed: {key} (its CREATE text)");
        }

        lines.AddRange(before.Entries.Keys.Where(k => !after.Contains(k)).Select(k => $"removed: {k}"));
        return lines;
    }

    /// <summary>A new column <see cref="NewColumnProblem" /> accepts is "added"; any other difference is "changed".</summary>
    public static IReadOnlyList<string> TableShape(string table, TableEntry before, TableEntry after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var lines = new List<string>();
        foreach (var (name, column) in after.Columns)
        {
            if (!before.Columns.TryGetValue(name, out var old))
            {
                lines.Add(NewColumnProblem(column) is { } problem ? $"changed: table {table} (new column {name} {problem})" : $"added: column {table}.{name}");
                continue;
            }

            var what = ColumnShape.Fields
                .Where(f => !string.Equals(f.Value(old), f.Value(column), StringComparison.Ordinal))
                .Select(f => $"{f.Key} {Shown(f.Value(old))} -> {Shown(f.Value(column))}")
                .ToList();
            if (what.Count > 0)
                lines.Add($"changed: table {table} (column {name} {string.Join(", ", what)})");
        }

        lines.AddRange(before.Columns.Keys.Where(n => !after.Columns.ContainsKey(n)).Select(n => $"changed: table {table} (column {n} removed)"));
        foreach (var (kind, part) in LineParts)
        {
            IReadOnlyList<string> old = part(before), now = part(after);
            lines.AddRange(old.Where(x => !now.Contains(x, StringComparer.Ordinal)).Select(x => $"changed: table {table} ({kind} removed: {x})"));
            lines.AddRange(now.Where(x => !old.Contains(x, StringComparer.Ordinal)).Select(x => $"changed: table {table} ({kind} added: {x})"));
        }

        if (!string.Equals(before.Options, after.Options, StringComparison.Ordinal))
            lines.Add($"changed: table {table} (options {Shown(before.Options)} -> {Shown(after.Options)})");
        return lines;
    }

    /// <summary>
    ///     Null for an addition: NULL-able or defaulted, outside the primary key, not generated or hidden, so existing rows
    ///     stay valid.
    /// </summary>
    public static string? NewColumnProblem(ColumnShape column)
    {
        ArgumentNullException.ThrowIfNull(column);
        if (!string.Equals(column.PrimaryKey, "0", StringComparison.Ordinal))
            return "in the primary key";
        if (column.Hidden is not ("" or "0"))
            return "generated or hidden";
        return string.Equals(column.NotNull, "1", StringComparison.Ordinal) && SchemaPatterns.NoDefault().IsMatch(column.Default) ? "NOT NULL without a default" : null;
    }

    private static string Shown(string value)
    {
        return value.Length > 0 ? value : "none";
    }
}
