using System.Globalization;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Storage;

/// <summary>Checks that the change log explains the tables: each row's last logged <c>After</c> equals the row as stored.</summary>
public static partial class LogVerifier
{
    private static readonly JsonSerializerOptions
        Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly string[] NumericTypeNames = ["INT", "REAL", "FLOA", "DOUB"];

    /// <summary>
    ///     For each entity (log name to table name), compares every row with the last <c>After</c> logged for its id: the same
    ///     fields (camelCase column names), equal values by column semantics (INTEGER 1 equals <c>true</c>, TEXT <c>'3.0'</c>
    ///     equals <c>3</c>). Run it inside one read transaction for a consistent snapshot.
    /// </summary>
    /// <returns>One line per mismatch, e.g. <c>task #12: title log="x" row="y"</c>; empty when the log and the tables agree.</returns>
    /// <exception cref="ArgumentException">A table name that is not a plain identifier or not a table of the database.</exception>
    public static Task<IReadOnlyList<string>> VerifyAsync(SqliteConnection c,
        IReadOnlyDictionary<string, string> entityTables,
        CancellationToken ct)
    {
        return VerifyAsync(c, entityTables, null, ct);
    }

    /// <summary>
    ///     <see cref="VerifyAsync(SqliteConnection, IReadOnlyDictionary{string, string}, CancellationToken)" /> on a database a
    ///     newer build may have widened (a binaries rollback): a column outside <paramref name="mappedColumns" /> (table to the
    ///     columns this build maps) that a row's last log row lacks is checked against what this build's writes leave there,
    ///     the row's newest logged value of it, else the column's plain default. Every other missing field is reported.
    /// </summary>
    /// <param name="mappedColumns">Null, or a table absent from it: every column must be in the last log row.</param>
    public static async Task<IReadOnlyList<string>> VerifyAsync(SqliteConnection c,
        IReadOnlyDictionary<string, string> entityTables,
        IReadOnlyDictionary<string, IReadOnlySet<string>>? mappedColumns, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entityTables);
        var lines = new List<string>();
        foreach (var (entity, table) in entityTables)
        {
            var logged = await LastAfterAsync(c, entity, ct).ConfigureAwait(false);
            var known = await KnownTableAsync(c, table, ct).ConfigureAwait(false);
            var newer = mappedColumns is not null && mappedColumns.TryGetValue(table, out var mapped)
                ? await NewerColumnsAsync(c, known, mapped, ct).ConfigureAwait(false)
                : [];
            var absent = new List<Absent>();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = SelectAllSql(known);
                using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                var idColumn = r.GetOrdinal(nameof(ILogged.Id));
                while (await r.ReadAsync(ct).ConfigureAwait(false))
                {
                    var id = r.GetInt64(idColumn);
                    if (logged.Remove(id, out var after))
                        Compare(entity, id, after, r, newer, absent, lines);
                    else
                        lines.Add($"{entity} #{id}: no log row");
                }
            }

            foreach (var a in absent)
            {
                var (ok, expected) = await CheckAbsentAsync(c, entity, a.Id, a.Field, a.Default, a.Stored, ct)
                    .ConfigureAwait(false);
                if (expected is null)
                    lines.Add($"{entity} #{a.Id}: {a.Field} not in log, no plain default, row={Render(a.Stored)}");
                else if (!ok)
                    lines.Add($"{entity} #{a.Id}: {a.Field} not in log, expected={expected} row={Render(a.Stored)}");
            }

            lines.AddRange(logged.Keys.Order().Select(id => $"{entity} #{id}: logged but not in {table}"));
        }

        return lines;
    }

    /// <summary>Log entity name to table name for every <see cref="LogEntityAttribute" /> entity of the context's model.</summary>
    public static Dictionary<string, string> LoggedTables(DbContext db)
    {
        return db.Model.GetEntityTypes()
            .Where(t => t.ClrType.GetCustomAttribute<LogEntityAttribute>() is not null)
            .ToDictionary(t => t.ClrType.GetCustomAttribute<LogEntityAttribute>()!.Name, t => t.GetTableName()!);
    }

    /// <summary>Table name to the columns the context's model maps there, per logged entity: what this build logs.</summary>
    public static Dictionary<string, IReadOnlySet<string>> MappedColumns(DbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        var mapped = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        foreach (var t in db.Model.GetEntityTypes()
                     .Where(t => t.ClrType.GetCustomAttribute<LogEntityAttribute>() is not null))
        {
            var columns = new HashSet<string>(StringComparer.Ordinal);
            if (mapped.TryGetValue(t.GetTableName()!, out var known))
                columns.UnionWith(known);
            columns.UnionWith(t.GetProperties().Select(p => p.GetColumnName()));
            mapped[t.GetTableName()!] = columns;
        }

        return mapped;
    }

    private static void Compare(string entity, long id, string after, SqliteDataReader r,
        Dictionary<string, string?> newer, List<Absent> absent,
        List<string> lines)
    {
        using var doc = JsonDocument.Parse(after);
        var fields = doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
        for (var i = 0; i < r.FieldCount; i++)
        {
            var name = JsonNamingPolicy.CamelCase.ConvertName(r.GetName(i));
            var value = r.GetValue(i);
            if (!fields.Remove(name, out var logged))
            {
                if (newer.TryGetValue(r.GetName(i), out var dflt))
                    absent.Add(new Absent(id, name, value, dflt));
                else
                    lines.Add($"{entity} #{id}: {name} not in log, row={Render(value)}");
            }
            else if (!AreEqual(logged, value))
            {
                lines.Add($"{entity} #{id}: {name} log={logged.GetRawText()} row={Render(value)}");
            }
        }

        lines.AddRange(fields.Select(f => $"{entity} #{id}: {f.Key} not a column, log={f.Value.GetRawText()}"));
    }

    /// <summary>
    ///     The columns of <paramref name="checkedTable" /> outside <paramref name="mapped" /> (matched case-insensitively, as
    ///     SQLite does), each with its default as JSON (<c>null</c> when none; a C# null when not a plain literal).
    /// </summary>
    private static async Task<Dictionary<string, string?>> NewerColumnsAsync(SqliteConnection c, string checkedTable,
        IReadOnlySet<string> mapped,
        CancellationToken ct)
    {
        var mine = new HashSet<string>(mapped, StringComparer.OrdinalIgnoreCase);
        var defaults = await ColumnDefaultsAsync(c, checkedTable, ct).ConfigureAwait(false);
        return defaults.Where(d => !mine.Contains(d.Key))
            .ToDictionary(d => d.Key, d => d.Value, StringComparer.Ordinal);
    }

    /// <summary>
    ///     Every column of <paramref name="checkedTable" /> (a name <see cref="KnownTableAsync" /> passed) with its default as
    ///     JSON (<see cref="DefaultJson" />).
    /// </summary>
    internal static async Task<Dictionary<string, string?>> ColumnDefaultsAsync(SqliteConnection c, string checkedTable,
        CancellationToken ct)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT name, type, dflt_value, \"notnull\" FROM pragma_table_info($t)";
        cmd.Parameters.AddWithValue("$t", checkedTable);
        using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var defaults = new Dictionary<string, string?>(StringComparer.Ordinal);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            var none = await r.IsDBNullAsync(2, ct).ConfigureAwait(false);
            // A NOT NULL column without a default (a table rebuild drops them) has no value to expect, not NULL.
            defaults.Add(r.GetString(0),
                none && r.GetInt64(3) != 0 ? null : DefaultJson(none ? null : r.GetString(2), r.GetString(1)));
        }

        return defaults;
    }

    /// <summary>
    ///     What this build's writes leave in a column its log rows lack: the row's newest logged value of
    ///     <paramref name="field" />, else <paramref name="columnDefault" /> (JSON; null when the column has no plain default).
    /// </summary>
    /// <returns>The expected JSON (null when there is none to compare) and whether <paramref name="stored" /> equals it.</returns>
    internal static async Task<(bool Ok, string? Expected)> CheckAbsentAsync(SqliteConnection c, string entity, long id,
        string field,
        string? columnDefault, object stored, CancellationToken ct)
    {
        var expected = await NewestLoggedAsync(c, entity, id, field, ct).ConfigureAwait(false) ?? columnDefault;
        if (expected is null)
            return (false, null);
        using var doc = JsonDocument.Parse(expected);
        return (AreEqual(doc.RootElement, stored), expected);
    }

    /// <summary>
    ///     A column default (SQL text) as a JSON value: <c>NULL</c>, <c>TRUE</c>/<c>FALSE</c>, a number or a quoted string (a
    ///     quoted number on an INTEGER or REAL column is the number); null for anything else.
    /// </summary>
    internal static string? DefaultJson(string? sql, string? columnType = null)
    {
        if (sql is null || sql.Equals("NULL", StringComparison.OrdinalIgnoreCase))
            return "null";
        if (sql.Equals("TRUE", StringComparison.OrdinalIgnoreCase))
            return "true";
        if (sql.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
            return "false";
        if (QuotedText().Match(sql) is { Success: true } m)
        {
            var text = m.Groups[1].Value.Replace("''", "'", StringComparison.Ordinal);
            return IsNumeric(columnType) && NumberAsJson(text) is { } number
                ? number
                : JsonSerializer.Serialize(text, Json);
        }

        return NumberAsJson(sql);
    }

    private static string? NumberAsJson(string text)
    {
        return NumberLiteral().IsMatch(text) &&
               decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            ? JsonSerializer.Serialize(d)
            : null;
    }

    /// <summary>SQLite's INTEGER and REAL affinities (the column's declared type contains INT, or REAL, FLOA, DOUB).</summary>
    private static bool IsNumeric(string? columnType)
    {
        return columnType is not null &&
               NumericTypeNames.Any(t => columnType.Contains(t, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The newest logged value of the row's <paramref name="field" />, as JSON; null when no log row has it.</summary>
    private static async Task<string?> NewestLoggedAsync(SqliteConnection c, string entity, long id, string field,
        CancellationToken ct)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT After FROM log_Change WHERE Entity = $entity AND EntityId = $id ORDER BY Seq DESC";
        cmd.Parameters.AddWithValue("$entity", entity);
        cmd.Parameters.AddWithValue("$id", id);
        using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await r.ReadAsync(ct).ConfigureAwait(false))
        {
            using var doc = JsonDocument.Parse(r.GetString(0));
            if (doc.RootElement.TryGetProperty(field, out var value))
                return value.GetRawText();
        }

        return null;
    }

    /// <summary>A logged JSON value against a stored SQLite value (null, INTEGER, REAL, TEXT or BLOB).</summary>
    internal static bool AreEqual(JsonElement logged, object stored)
    {
        return (logged.ValueKind, stored) switch
        {
            (JsonValueKind.Null, DBNull) => true,
            (JsonValueKind.True, long n) => n == 1,
            (JsonValueKind.False, long n) => n == 0,
            (JsonValueKind.Number, long n) => logged.TryGetDecimal(out var d) && d == n,
            (JsonValueKind.Number, double x) => logged.TryGetDouble(out var d) && d.Equals(x),
            // EF stores decimal as TEXT; the log holds the CLR value as a JSON number.
            (JsonValueKind.Number, string s) => logged.TryGetDecimal(out var d)
                                                && decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture,
                                                    out var t) && d == t,
            (JsonValueKind.String, string s) => logged.GetString() == s,
            (JsonValueKind.String, byte[] b) => logged.TryGetBytesFromBase64(out var l) && l.AsSpan().SequenceEqual(b),
            _ => false
        };
    }

    private static string Render(object stored)
    {
        return stored switch
        {
            DBNull => "null",
            string or byte[] => JsonSerializer.Serialize(stored, Json),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => stored.ToString() ?? ""
        };
    }

    /// <summary>The last <c>After</c> of every id of the entity.</summary>
    private static async Task<Dictionary<long, string>> LastAfterAsync(SqliteConnection c, string entity,
        CancellationToken ct)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
                          SELECT EntityId, After FROM log_Change
                          WHERE Seq IN (SELECT max(Seq) FROM log_Change WHERE Entity = $entity GROUP BY EntityId)
                          """;
        cmd.Parameters.AddWithValue("$entity", entity);
        using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var last = new Dictionary<long, string>();
        while (await r.ReadAsync(ct).ConfigureAwait(false))
            last.Add(r.GetInt64(0), r.GetString(1));
        return last;
    }

    /// <summary>
    ///     The table name, checked to be a plain identifier naming a table: an identifier cannot be a parameter, so only a
    ///     name that passed this reaches <see cref="SelectAllSql" />.
    /// </summary>
    internal static async Task<string> KnownTableAsync(SqliteConnection c, string table, CancellationToken ct)
    {
        if (!Identifier().IsMatch(table))
            throw new ArgumentException($"'{table}' is not a plain table name", nameof(table));
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = $name";
        cmd.Parameters.AddWithValue("$name", table);
        if (Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture) == 0)
            throw new ArgumentException($"no table {table}", nameof(table));
        return table;
    }

    internal static string SelectAllSql(string checkedTable)
    {
        return string.Concat("SELECT * FROM \"", checkedTable, "\" ORDER BY Id");
    }

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*\z")]
    private static partial Regex Identifier();

    [GeneratedRegex(@"^'((?:[^']|'')*)'\z")]
    private static partial Regex QuotedText();

    [GeneratedRegex(@"^[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?\z")]
    private static partial Regex NumberLiteral();

    /// <summary>A column a newer build added that a row's last log row lacks: checked once the table's rows are read.</summary>
    private sealed record Absent(long Id, string Field, object Stored, string? Default);
}