using AgentsHub.Install.Schema;
using Microsoft.Data.Sqlite;

namespace AgentsHub.Install.Tests.Fakes.Schema;

/// <summary>
///     Real SQLite files in a temp folder, made one statement at a time as EF runs a migration, with the hub's shape in
///     small.
/// </summary>
internal sealed class SchemaWorld : IDisposable
{
    private const string Constraint = "CONSTRAINT ";

    /// <summary>A table with a column CHECK, a table CHECK and a foreign key; an index and a trigger sit on it.</summary>
    public static readonly IReadOnlyList<KeyValuePair<string, string>> TaskParts =
    [
        new("Id", "\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_ubt_Task\" PRIMARY KEY AUTOINCREMENT"),
        new("ProjectId", "\"ProjectId\" INTEGER NOT NULL"),
        new("Title", "\"Title\" TEXT NOT NULL"),
        new("Status", "\"Status\" TEXT NOT NULL CHECK (\"Status\" IN ('open', 'done'))"),
        new("Ck", "CONSTRAINT \"CK_ubt_Task_Title\" CHECK (length(\"Title\") > 0)"),
        new("Fk", "CONSTRAINT \"FK_ubt_Task_ubt_Project_ProjectId\" FOREIGN KEY (\"ProjectId\") REFERENCES \"ubt_Project\" (\"Id\") ON DELETE CASCADE"),
    ];

    /// <summary>
    ///     Everything the text parser must read past, including ',' and ')' inside a literal, a quoted name and two comments.
    /// </summary>
    public static readonly IReadOnlyList<KeyValuePair<string, string>> RootParts =
    [
        new("Id", "\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_mem_Root\" PRIMARY KEY AUTOINCREMENT"),
        new("Path", "\"Path\" TEXT NOT NULL COLLATE NOCASE"),
        new("Rank", "\"Rank\" INTEGER NOT NULL DEFAULT 0"),
        new("Size", "\"Size\" INTEGER NULL"),
        new("Half", "\"Half\" INTEGER GENERATED ALWAYS AS (\"Size\" / 2) VIRTUAL"),
        new("ProjectRef", "\"ProjectRef\" INTEGER NULL REFERENCES \"ubt_Project\" (\"Id\")"),
        new("Note", "\"Note\" TEXT NULL CHECK (\"Note\" <> 'a,b)')"),
        new("Odd", "\"Odd, (name)\" TEXT NULL -- a comment, with 'quote' and )\n"),
        new("Uq", "CONSTRAINT \"AK_mem_Root_Path\" UNIQUE (\"Path\") /* block, ) */"),
    ];

    /// <summary>The base every snapshot starts from.</summary>
    public static readonly IReadOnlyList<string> Base =
    [
        $"CREATE TABLE \"mem_Root\" ({string.Join(", ", RootParts.Select(p => p.Value))})",
        "INSERT INTO \"mem_Root\" (\"Path\", \"Size\") VALUES ('C:\\m', 4)",
        "CREATE TABLE \"ubt_Project\" (\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_ubt_Project\" PRIMARY KEY AUTOINCREMENT, \"Key\" TEXT NOT NULL, CONSTRAINT \"AK_ubt_Project_Key\" UNIQUE (\"Key\"))",
        $"CREATE TABLE \"ubt_Task\" ({string.Join(", ", TaskParts.Select(p => p.Value))})",
        "CREATE INDEX \"IX_ubt_Task_Status\" ON \"ubt_Task\" (\"Status\")",
        "CREATE TRIGGER tr_Task AFTER UPDATE ON ubt_Task BEGIN SELECT 1; END",
        "CREATE TABLE \"log_Change\" (\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_log_Change\" PRIMARY KEY AUTOINCREMENT, \"TaskId\" INTEGER NOT NULL)",
        "INSERT INTO \"ubt_Project\" (\"Key\") VALUES ('DM')",
        "INSERT INTO \"ubt_Task\" (\"ProjectId\", \"Title\", \"Status\") VALUES (1, 't', 'open')",
    ];

    private static readonly string[] RootCopy = ["Id", "Path", "Rank", "Size", "ProjectRef", "Note", "Odd, (name)"];
    private static readonly string[] TaskCopy = ["Id", "ProjectId", "Title", "Status"];

    private readonly string _folder = Directory.CreateTempSubdirectory("aghub-schema-").FullName;

    public void Dispose()
    {
        Directory.Delete(_folder, true);
    }

    /// <summary>One statement each; foreign keys off (this SQLite turns them on by default), so a table may name one made later.</summary>
    public string NewFile(IEnumerable<string> statements)
    {
        var path = Path.Combine(_folder, $"schema-{Guid.NewGuid():N}.db");
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, ForeignKeys = false }.ToString());
        connection.Open();
        foreach (var statement in statements)
        {
            using var command = connection.CreateCommand();
            command.CommandText = statement;
            command.ExecuteNonQuery();
        }

        return path;
    }

    public SchemaSnapshot SchemaOf(params IEnumerable<string> sql)
    {
        return SchemaReader.Read(NewFile(Base.Concat(sql)));
    }

    /// <summary>EF's rebuild of ubt_Task with parts replaced, added or dropped, the rows copied.</summary>
    public static IReadOnlyList<string> TaskRebuild(IReadOnlyDictionary<string, string>? over = null, string[]? drop = null, string join = ", ")
    {
        drop ??= [];
        var dropped = drop;
        var copy = string.Join(", ", TaskCopy.Where(c => !dropped.Contains(c, StringComparer.Ordinal)).Select(c => $"\"{c}\""));
        return
        [
            $"CREATE TABLE \"ef_temp_ubt_Task\" ({string.Join(join, Parts(TaskParts, over, drop))})",
            $"INSERT INTO \"ef_temp_ubt_Task\" ({copy}) SELECT {copy} FROM \"ubt_Task\"",
            "DROP TABLE \"ubt_Task\"",
            "ALTER TABLE \"ef_temp_ubt_Task\" RENAME TO \"ubt_Task\"",
            "CREATE INDEX \"IX_ubt_Task_Status\" ON \"ubt_Task\" (\"Status\")",
            "CREATE TRIGGER tr_Task AFTER UPDATE ON ubt_Task BEGIN SELECT 1; END",
        ];
    }

    /// <summary>EF's rebuild of mem_Root; <paramref name="tail" /> follows the column list.</summary>
    public static IReadOnlyList<string> RootRebuild(IReadOnlyDictionary<string, string>? over = null, string[]? drop = null, string tail = "")
    {
        drop ??= [];
        var dropped = drop;
        var copy = string.Join(", ", RootCopy
            .Where(c => !dropped.Contains(c, StringComparer.Ordinal) && (!string.Equals(c, "Odd, (name)", StringComparison.Ordinal) || !dropped.Contains("Odd", StringComparer.Ordinal)))
            .Select(c => $"\"{c}\""));
        return
        [
            $"CREATE TABLE \"ef_temp_mem_Root\" ({string.Join(", ", Parts(RootParts, over, drop))}){tail}",
            $"INSERT INTO \"ef_temp_mem_Root\" ({copy}) SELECT {copy} FROM \"mem_Root\"",
            "DROP TABLE \"mem_Root\"",
            "ALTER TABLE \"ef_temp_mem_Root\" RENAME TO \"mem_Root\"",
        ];
    }

    // columns before table constraints, as EF writes them
    private static List<string> Parts(IReadOnlyList<KeyValuePair<string, string>> parts, IReadOnlyDictionary<string, string>? over, string[] drop)
    {
        var kept = parts.Where(p => !drop.Contains(p.Key, StringComparer.Ordinal)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var order = parts.Select(p => p.Key).Where(kept.ContainsKey).ToList();
        foreach (var (key, value) in over ?? new Dictionary<string, string>(StringComparer.Ordinal))
        {
            if (!kept.ContainsKey(key))
                order.Add(key);
            kept[key] = value;
        }

        var values = order.ConvertAll(k => kept[k]);
        return [.. values.Where(v => !v.StartsWith(Constraint, StringComparison.Ordinal)), .. values.Where(v => v.StartsWith(Constraint, StringComparison.Ordinal))];
    }
}
