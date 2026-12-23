using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using AgentsHub.Storage;
using Microsoft.Data.Sqlite;

namespace AgentsHub.Install.Schema;

/// <summary>
///     Reads the schema of a database copy, never the live database: read-only and unpooled, so no handle stays behind.
///     Virtual tables carry their SQL only, since their module may be missing here.
/// </summary>
public static class SchemaReader
{
    private const string Objects =
        "select type, name, ifnull(sql, '') from sqlite_master where name not like 'sqlite\\_autoindex\\_%' escape '\\' order by type, name";

    private const string RealTables = "m.type = 'table' and ifnull(m.sql, '') not like 'CREATE VIRTUAL %'";

    private const string ColumnsSql =
        "select m.name, p.name, p.type, p.\"notnull\", ifnull(p.dflt_value, ''), p.pk, p.hidden from sqlite_master m join pragma_table_xinfo(m.name) p where "
        + RealTables + " order by m.name, p.cid";

    private const string ForeignKeysSql =
        "select m.name, f.id, f.\"table\", f.\"from\", ifnull(f.\"to\", ''), f.on_update, f.on_delete, f.\"match\" from sqlite_master m join pragma_foreign_key_list(m.name) f where "
        + RealTables + " order by m.name, f.id, f.seq";

    private const string IndexesSql =
        "select m.name, l.name, l.origin, ifnull(i.name, '') from sqlite_master m join pragma_index_list(m.name) l join pragma_index_info(l.name) i where "
        + RealTables + " and l.origin <> 'c' order by m.name, l.name, i.seqno";

    /// <summary>A missing or unreadable file throws <see cref="SqliteException" />.</summary>
    public static SchemaSnapshot Read(string copyPath)
    {
        using var connection = DatabaseCopy.OpenReadOnly(copyPath);
        var entries = new OrderedDictionary<string, SchemaEntry>(StringComparer.OrdinalIgnoreCase);
        var tables = new Dictionary<string, TableParts>(StringComparer.OrdinalIgnoreCase);
        using var objects = connection.CreateCommand();
        objects.CommandText = Objects;
        foreach (var row in Query(objects))
        {
            var key = $"{row[0]} {row[1]}";
            entries[key] = new SqlEntry(row[2]);
            if (string.Equals(row[0], "table", StringComparison.Ordinal) && !SchemaPatterns.VirtualTable().IsMatch(row[2]))
                tables[row[1]] = new TableParts(row[2], TableDefinition.Parse(row[2]), RowCount(connection, row[1]));
        }

        using var columns = connection.CreateCommand();
        columns.CommandText = ColumnsSql;
        foreach (var row in Query(columns))
        {
            if (tables.TryGetValue(row[0], out var table))
                table.Columns[row[1]] = new ColumnShape(row[2], row[3], row[4], row[5], row[6], table.Definition.Columns.GetValueOrDefault(row[1], ColumnExtras.None));
        }

        foreach (var (name, line) in ReadForeignKeys(connection))
            tables.GetValueOrDefault(name)?.ForeignKeys.Add(line);
        foreach (var (name, line) in ReadConstraintIndexes(connection))
            tables.GetValueOrDefault(name)?.Indexes.Add(line);
        foreach (var (name, table) in tables)
            entries[$"table {name}"] = table.ToEntry();
        return new SchemaSnapshot(entries);
    }

    public static long RowCount(string copyPath, string table)
    {
        using var connection = DatabaseCopy.OpenReadOnly(copyPath);
        return RowCount(connection, table);
    }


    // CA2100 and S2077 fire without these: a table name cannot be a bound parameter, so it is quoted with its quotes doubled
    [SuppressMessage("Security", "CA2100", Justification = "a name read from sqlite_master, quoted as an identifier; no value is in the text")]
    [SuppressMessage("Security", "S2077", Justification = "a name read from sqlite_master, quoted as an identifier; no value is in the text")]
    private static long RowCount(SqliteConnection connection, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"select count(*) from \"{table.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    // the columns of a key stay in their order
    private static IEnumerable<(string Table, string Line)> ReadForeignKeys(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = ForeignKeysSql;
        return Query(command)
            .GroupBy(r => (Table: r[0], Id: r[1]))
            .Select(g =>
            {
                var first = g.First();
                return (g.Key.Table,
                    $"({string.Join(',', g.Select(r => r[3]))}) -> {first[2]}({string.Join(',', g.Select(r => r[4]))}) on update {first[5]} on delete {first[6]} match {first[7]}");
            });
    }

    // the indexes UNIQUE and PRIMARY KEY constraints made
    private static IEnumerable<(string Table, string Line)> ReadConstraintIndexes(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = IndexesSql;
        return Query(command)
            .GroupBy(r => (Table: r[0], Index: r[1]))
            .Select(g =>
            {
                var kind = string.Equals(g.First()[2], "pk", StringComparison.Ordinal) ? "primary key" : "unique";
                return (g.Key.Table, $"{kind}({string.Join(',', g.Select(r => r[3]))})");
            });
    }

    // each caller sets a constant command text, where the analyzer sees it (CA2100)
    private static List<string[]> Query(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        var rows = new List<string[]>();
        while (reader.Read())
        {
            var row = new string[reader.FieldCount];
            for (var i = 0; i < row.Length; i++)
                row[i] = reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture) ?? "";
            rows.Add(row);
        }

        return rows;
    }

    private sealed class TableParts(string sql, TableDefinition definition, long rows)
    {
        public TableDefinition Definition { get; } = definition;
        public OrderedDictionary<string, ColumnShape> Columns { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> ForeignKeys { get; } = [];
        public List<string> Indexes { get; } = [];

        public TableEntry ToEntry()
        {
            return new TableEntry(sql, rows, Definition.Options, Columns, Ordered(ForeignKeys), Ordered(Definition.Constraints), Ordered(Indexes));
        }

        private static string[] Ordered(IEnumerable<string> lines)
        {
            return [.. lines.Order(StringComparer.Ordinal)];
        }
    }
}
