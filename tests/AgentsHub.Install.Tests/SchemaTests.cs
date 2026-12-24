using System.Text.RegularExpressions;
using AgentsHub.Install.Schema;
using AgentsHub.Install.Tests.Fakes.Schema;
using Microsoft.Data.Sqlite;

namespace AgentsHub.Install.Tests;

/// <summary>The schema check of the preflight copy over real temp SQLite files, and the task count of two verified copies.</summary>
public sealed class SchemaTests : IDisposable
{
    private const string SiteUser = "CREATE TABLE \"site_User\" (\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_site_User\" PRIMARY KEY AUTOINCREMENT)";
    private const string Accepted = "accepted (-AllowSchemaChange)";
    private const string Alters = "changes or removes";
    private const string Optimize = "INSERT INTO \"mem_Plain\" (\"mem_Plain\") VALUES ('optimize')";

    private static readonly Dictionary<string, Action<SchemaWorld>> Cases = new(StringComparer.Ordinal)
    {
        ["a copy is read read-only"] = ACopyIsReadReadOnly,
        ["the task count of two verified copies may not fall"] = TheTaskCountMayNotFall,
        ["the text parser"] = TheTextParser,
        ["a migration may only add"] = AMigrationMayOnlyAdd,
        ["a new nullable or defaulted column is an addition"] = ANewNullableOrDefaultedColumnIsAnAddition,
        ["a removed or changed column, constraint or key is a change"] = ARemovedOrChangedColumnConstraintOrKeyIsAChange,
        ["every compared part counts"] = EveryComparedPartCounts,
        ["against the preflight copy"] = AgainstThePreflightCopy,
        ["FTS5 and rows"] = Fts5AndRows,
        ["rows of derived tables may fall"] = RowsOfDerivedTablesMayFall,
    };

    private readonly SchemaWorld _world = new();

    public static TheoryData<string> Rows => new(Cases.Keys);

    public void Dispose()
    {
        _world.Dispose();
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void EverySchemaCase_Holds(string row)
    {
        Assert.True(Cases.TryGetValue(row, out var check), $"no case for {row}");
        check(_world);
    }

    private static string Passed(SchemaCheckOutcome outcome)
    {
        return Assert.IsType<SchemaCheckPassed>(outcome).Line;
    }

    private static string Refused(SchemaCheckOutcome outcome)
    {
        return Assert.IsType<SchemaCheckRefused>(outcome).Reason;
    }

    private static Dictionary<string, string> Over(string key, string value)
    {
        return new Dictionary<string, string>(StringComparer.Ordinal) { [key] = value };
    }

    private static void ACopyIsReadReadOnly(SchemaWorld world)
    {
        var a = world.NewFile(["create table tasks (id integer primary key, title text)"]);
        var b = world.NewFile(["create table tasks (id integer primary key, title text)"]);
        Assert.Empty(SchemaComparison.Compare(SchemaReader.Read(a), SchemaReader.Read(b)));
        var c = world.NewFile(["create table tasks (id integer primary key, title text)", "create table mem_facts (id integer primary key)"]);
        Assert.Equal(["added: table mem_facts"], SchemaComparison.Compare(SchemaReader.Read(a), SchemaReader.Read(c)));

        var bytes = File.ReadAllBytes(c);
        _ = SchemaReader.Read(c);
        Assert.Equal(bytes, File.ReadAllBytes(c));
        var missing = Path.Combine(Path.GetDirectoryName(a)!, "missing.db"); // a is a file the world made in its folder
        Assert.Throws<SqliteException>(() => SchemaReader.Read(missing));
        Assert.False(File.Exists(missing), "a read never creates the file");
    }

    private static void TheTaskCountMayNotFall(SchemaWorld world)
    {
        string Tasks(int count) => world.NewFile(["create table ubt_Task (Id integer primary key)", .. Enumerable.Repeat("insert into ubt_Task default values", count)]);
        var before = Tasks(3);
        Assert.Equal(new TaskCountCheck(3, 2, "the task count fell from 3 to 2"), TaskCount.Compare(before, Tasks(2)));
        Assert.Equal(new TaskCountCheck(3, 4, null), TaskCount.Compare(before, Tasks(4)));
    }

    private static void TheTextParser(SchemaWorld world)
    {
        var part = TableDefinition.Parse("CREATE TABLE t (\"a, (b)\" TEXT CHECK (\"a, (b)\" <> 'x,  y)') -- it's ) here\n, c INT /* d, ) ' */ COLLATE NOCASE, [e)] INT)");
        Assert.Equal("a, (b)|c|e)", string.Join('|', part.Columns.Keys.Order(StringComparer.Ordinal)));
        Assert.Equal("check on a, (b): CHECK(a, (b) <> 'x,  y)')", string.Join('|', part.Constraints));
        Assert.Equal("NOCASE", part.Columns["c"].Collate);
        Assert.Equal("x = 'a  b' AND y", SqlText.Format("x  =  'a  b' /* c */ AND \"y\""));

        // a COLLATE, an 'AS (' and a CHECK inside parentheses belong to an expression, not to the column
        part = TableDefinition.Parse("CREATE TABLE t (x TEXT DEFAULT (y AS (1)) CHECK ((x COLLATE NOCASE) <> 'a' AND (CHECK (1))) COLLATE BINARY)");
        Assert.Equal("BINARY", part.Columns["x"].Collate);
        Assert.Equal("", part.Columns["x"].Generated);
        Assert.Single(part.Constraints);

        // EF Core 11 quotes the collation's name; an older table of the same shape does not
        part = TableDefinition.Parse("CREATE TABLE t (x TEXT COLLATE \"NOCASE\" NOT NULL)");
        Assert.Equal("NOCASE", part.Columns["x"].Collate);
        _ = world;
    }

    private static void AgainstThePreflightCopy(SchemaWorld world)
    {
        var before = world.SchemaOf();
        var expected = world.SchemaOf(SiteUser);
        var line = Passed(SchemaCheck.Check(expected, expected, before, false));
        Assert.Contains("preflight", line, StringComparison.Ordinal);
        Assert.Contains("added: table site_User", line, StringComparison.Ordinal);

        var extra = world.SchemaOf(SiteUser, "CREATE TABLE stray (x)");
        var column = world.SchemaOf(SiteUser, "ALTER TABLE \"ubt_Task\" ADD \"Stray\" TEXT NULL");
        var text = world.SchemaOf([SiteUser, .. SchemaWorld.TaskRebuild(join: ",  ")]);
        foreach (var (after, match) in new[]
                 {
                     (before, "removed: table site_User"), (extra, "added: table stray"), (column, "added: column ubt_Task.Stray"),
                     (text, "changed: table ubt_Task (its CREATE text)"),
                 })
        {
            var reason = Refused(SchemaCheck.Check(expected, after, before, false));
            Assert.Contains("preflight", reason, StringComparison.Ordinal);
            Assert.Contains(match, reason, StringComparison.Ordinal);
        }

        Assert.Contains("AllowSchemaChange", Passed(SchemaCheck.Check(expected, extra, before, true)), StringComparison.Ordinal);
        Assert.Contains("no schema of the preflight", Refused(SchemaCheck.Check(null, expected, before, false)), StringComparison.Ordinal);
    }

    private static void AssertAlteration(SchemaSnapshot expected, SchemaSnapshot before, string match)
    {
        var reason = Refused(SchemaCheck.Check(expected, expected, before, false));
        Assert.Contains(Alters, reason, StringComparison.Ordinal);
        Assert.Contains(match, reason, StringComparison.Ordinal);
        Assert.Contains(Accepted, Passed(SchemaCheck.Check(expected, expected, before, true)), StringComparison.Ordinal);
    }

    private static void AMigrationMayOnlyAdd(SchemaWorld world)
    {
        var before = world.SchemaOf();
        AssertAlteration(world.SchemaOf("DROP INDEX \"IX_ubt_Task_Status\""), before, "removed: index IX_ubt_Task_Status");
        AssertAlteration(world.SchemaOf("DROP TRIGGER tr_Task", "CREATE TRIGGER tr_Task AFTER UPDATE ON ubt_Task BEGIN SELECT 2; END"), before, "changed: trigger tr_Task");

        // additions pass: the site_ tables, an index, the mem_ objects of a switches-only run
        var added = world.SchemaOf("CREATE TABLE site_User (Id)", "CREATE INDEX ix_site_User ON site_User (Id)", "CREATE TABLE mem_Fact (Id)");
        var line = Passed(SchemaCheck.Check(added, added, before, false));
        foreach (var name in new[] { "added: table site_User", "added: index ix_site_User", "added: table mem_Fact" })
            Assert.Contains(name, line, StringComparison.Ordinal);
        Assert.Contains("nothing migrated", Passed(SchemaCheck.Check(before, before, before, false)), StringComparison.Ordinal);
        var same = world.SchemaOf(SchemaWorld.TaskRebuild());
        Assert.Contains("nothing migrated", Passed(SchemaCheck.Check(same, same, before, false)), StringComparison.Ordinal);

        // additions that change how an existing table behaves count as alterations
        AssertAlteration(world.SchemaOf("CREATE TRIGGER tr_new AFTER INSERT ON ubt_Task BEGIN SELECT 1; END"), before, "added: trigger tr_new");
        AssertAlteration(world.SchemaOf("CREATE UNIQUE INDEX \"ux_Task_Title\" ON \"ubt_Task\" (\"Title\")"), before, "added: index ux_Task_Title");
        var newUnique = world.SchemaOf("CREATE TABLE site_Key (Id)", "CREATE UNIQUE INDEX \"ux_site_Key\" ON \"site_Key\" (\"Id\")");
        Assert.Contains("added: index ux_site_Key", Passed(SchemaCheck.Check(newUnique, newUnique, before, false)), StringComparison.Ordinal);
    }

    private static void ANewNullableOrDefaultedColumnIsAnAddition(SchemaWorld world)
    {
        var before = world.SchemaOf();
        foreach (var (sql, matches) in new (IReadOnlyList<string>, string[])[]
                 {
                     (["ALTER TABLE \"log_Change\" ADD \"WriteId\" INTEGER NULL", "CREATE INDEX \"IX_log_Change_WriteId\" ON \"log_Change\" (\"WriteId\")"],
                         ["added: column log_Change.WriteId", "added: index IX_log_Change_WriteId"]),
                     (["ALTER TABLE \"ubt_Task\" ADD \"Rank\" INTEGER NOT NULL DEFAULT 0"], ["added: column ubt_Task.Rank"]),
                     (SchemaWorld.TaskRebuild(Over("Note", "\"Note\" TEXT NULL")), ["added: column ubt_Task.Note"]),
                 })
        {
            var expected = world.SchemaOf(sql);
            var line = Passed(SchemaCheck.Check(expected, expected, before, false));
            foreach (var match in matches)
                Assert.Contains(match, line, StringComparison.Ordinal);
            Assert.DoesNotMatch(new Regex("changed|removed|alter", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking), line);
        }

        // the live file without the preflight's column differs from it
        var withColumn = world.SchemaOf("ALTER TABLE \"log_Change\" ADD \"WriteId\" INTEGER NULL");
        var reason = Refused(SchemaCheck.Check(withColumn, before, before, false));
        Assert.Contains("differs from the preflight", reason, StringComparison.Ordinal);
        Assert.Contains("log_Change (column WriteId removed)", reason, StringComparison.Ordinal);
    }

    private static void ARemovedOrChangedColumnConstraintOrKeyIsAChange(SchemaWorld world)
    {
        var before = world.SchemaOf();
        string[] emptied =
        [
            "CREATE TABLE \"ef_temp_log_Change\" (\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_log_Change\" PRIMARY KEY AUTOINCREMENT, \"TaskId\" INTEGER NOT NULL, \"Kind\" TEXT NOT NULL)",
            "DROP TABLE \"log_Change\"", "ALTER TABLE \"ef_temp_log_Change\" RENAME TO \"log_Change\"",
        ];
        foreach (var (sql, match) in new (IReadOnlyList<string>, string)[]
                 {
                     (SchemaWorld.TaskRebuild(drop: ["Title", "Ck"]), "changed: table ubt_Task (column Title removed)"),
                     (SchemaWorld.TaskRebuild(Over("ProjectId", "\"ProjectId\" TEXT NOT NULL")), "changed: table ubt_Task (column ProjectId type INTEGER -> TEXT)"),
                     (SchemaWorld.TaskRebuild(Over("Title", "\"Title\" TEXT NULL")), "changed: table ubt_Task (column Title not null 1 -> 0)"),
                     (SchemaWorld.TaskRebuild(drop: ["Ck"]), "changed: table ubt_Task (constraint removed: CONSTRAINT CK_ubt_Task_Title CHECK(length(Title)"),
                     (SchemaWorld.TaskRebuild(Over("Status", "\"Status\" TEXT NOT NULL")), "changed: table ubt_Task (constraint removed: check on Status: CHECK(Status IN"),
                     (SchemaWorld.TaskRebuild(drop: ["Fk"]), "changed: table ubt_Task (foreign key removed: (ProjectId) -> ubt_Project(Id)"),
                     (SchemaWorld.TaskRebuild(Over("Uq", "CONSTRAINT \"AK_ubt_Task_Title\" UNIQUE (\"Title\")")), "changed: table ubt_Task (constraint index added: unique(Title))"),
                     (emptied, "changed: table log_Change (new column Kind NOT NULL without a default)"),
                 })
            AssertAlteration(world.SchemaOf(sql), before, match);
    }

    private static void EveryComparedPartCounts(SchemaWorld world)
    {
        var before = world.SchemaOf();
        Assert.Contains("nothing migrated", Passed(SchemaCheck.Check(world.SchemaOf(SchemaWorld.RootRebuild()), world.SchemaOf(SchemaWorld.RootRebuild()), before, false)),
            StringComparison.Ordinal);
        const string PlainId = "\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_mem_Root\" PRIMARY KEY";
        var deferred = SchemaWorld.TaskParts.Single(p => string.Equals(p.Key, "Fk", StringComparison.Ordinal)).Value + " DEFERRABLE INITIALLY DEFERRED";
        foreach (var (sql, line) in new (IReadOnlyList<string>, string)[]
                 {
                     (SchemaWorld.RootRebuild(Over("Path", "\"Path\" TEXT NOT NULL")), "changed: table mem_Root (column Path collate NOCASE -> none)"),
                     (SchemaWorld.RootRebuild(Over("Rank", "\"Rank\" INTEGER NOT NULL DEFAULT 1")), "changed: table mem_Root (column Rank default 0 -> 1)"),
                     (SchemaWorld.RootRebuild(Over("Id", PlainId)), "changed: table mem_Root (column Id autoincrement True -> False)"),
                     (SchemaWorld.RootRebuild(Over("Id", PlainId), tail: " WITHOUT ROWID"), "changed: table mem_Root (options none -> WITHOUT ROWID)"),
                     (SchemaWorld.RootRebuild(tail: " STRICT"), "changed: table mem_Root (options none -> STRICT)"),
                     (SchemaWorld.RootRebuild(Over("Note", "\"Note\" TEXT NULL CHECK (\"Note\" <> 'a, b)')")), "changed: table mem_Root (constraint added: check on Note: CHECK(Note <> 'a, b)'))"),
                     (SchemaWorld.RootRebuild(drop: ["Uq"]), "changed: table mem_Root (constraint index removed: unique(Path))"),
                     (SchemaWorld.RootRebuild(drop: ["Half"]), "changed: table mem_Root (column Half removed)"),
                     (SchemaWorld.RootRebuild(Over("Half", "\"Half\" INTEGER GENERATED ALWAYS AS (\"Size\" / 3) VIRTUAL")),
                         "changed: table mem_Root (column Half generated virtual (Size / 2) -> virtual (Size / 3))"),
                     (["ALTER TABLE \"mem_Root\" ADD \"Third\" INTEGER AS (\"Size\" / 3)"], "changed: table mem_Root (new column Third generated or hidden)"),
                     (["ALTER TABLE \"mem_Root\" ADD \"ProjectId\" INTEGER NULL REFERENCES \"ubt_Project\" (\"Id\")"],
                         "changed: table mem_Root (foreign key added: (ProjectId) -> ubt_Project(Id) on update NO ACTION on delete NO ACTION match NONE)"),
                     (SchemaWorld.RootRebuild(Over("Path", "\"Path\" TEXT NOT NULL ON CONFLICT REPLACE COLLATE NOCASE")),
                         "changed: table mem_Root (column Path on conflict none -> NOT NULL ON CONFLICT REPLACE)"),
                     (SchemaWorld.RootRebuild(Over("ProjectRef", "\"ProjectRef\" INTEGER NULL REFERENCES \"ubt_Project\" (\"Id\") DEFERRABLE INITIALLY DEFERRED")),
                         "changed: table mem_Root (column ProjectRef references REFERENCES ubt_Project(Id) -> REFERENCES ubt_Project(Id) DEFERRABLE INITIALLY DEFERRED)"),
                     (SchemaWorld.TaskRebuild(Over("Fk", deferred)),
                         "changed: table ubt_Task (constraint added: CONSTRAINT FK_ubt_Task_ubt_Project_ProjectId FOREIGN KEY(ProjectId) REFERENCES ubt_Project(Id) ON DELETE CASCADE DEFERRABLE INITIALLY DEFERRED)"),
                 })
        {
            var expected = world.SchemaOf(sql);
            Assert.Contains(line, Refused(SchemaCheck.Check(expected, expected, before, false)), StringComparison.Ordinal);
        }

        // AUTOINCREMENT added: the same pair the other way round
        var plain = world.SchemaOf(SchemaWorld.RootRebuild(Over("Id", PlainId)));
        Assert.Contains("changed: table mem_Root (column Id autoincrement False -> True)", Refused(SchemaCheck.Check(before, before, plain, false)), StringComparison.Ordinal);
    }

    private static void Fts5AndRows(SchemaWorld world)
    {
        string[] fts = ["CREATE VIRTUAL TABLE \"mem_FactFts\" USING fts5(\"Title\", \"Body\")", "INSERT INTO \"mem_FactFts\" (\"Title\", \"Body\") VALUES ('t', 'b')"];
        var before = world.SchemaOf(fts);
        var expected = world.SchemaOf([.. fts, "ALTER TABLE \"log_Change\" ADD \"WriteId\" INTEGER NULL", "INSERT INTO \"mem_FactFts\" (\"Title\", \"Body\") VALUES ('u', 'c')"]);
        var line = Passed(SchemaCheck.Check(expected, expected, before, false));
        Assert.Contains("added: column log_Change.WriteId", line, StringComparison.Ordinal);
        Assert.DoesNotContain("mem_FactFts", line, StringComparison.Ordinal);
        Assert.DoesNotContain("changed", line, StringComparison.Ordinal);

        var lost = world.SchemaOf("DELETE FROM \"ubt_Task\"");
        Assert.Contains("changed: table ubt_Task (rows 1 -> 0)", Refused(SchemaCheck.Check(lost, lost, world.SchemaOf(), false)), StringComparison.Ordinal);
        Assert.Matches(new Regex(@"rows 1 -> 0.*accepted \(-AllowSchemaChange\)", RegexOptions.NonBacktracking), Passed(SchemaCheck.Check(lost, lost, world.SchemaOf(), true)));
        var more = world.SchemaOf("INSERT INTO \"ubt_Task\" (\"ProjectId\", \"Title\", \"Status\") VALUES (1, 'u', 'done')");
        Assert.Contains("nothing migrated", Passed(SchemaCheck.Check(more, more, world.SchemaOf(), false)), StringComparison.Ordinal);
    }

    private static void RowsOfDerivedTablesMayFall(SchemaWorld world)
    {
        string[] fts =
        [
            "CREATE VIRTUAL TABLE \"ubt_TaskFts\" USING fts5(\"Title\", content='ubt_Task', content_rowid='Id')", "CREATE VIRTUAL TABLE \"mem_Plain\" USING fts5(\"Body\")",
            .. Enumerable.Range(1, 6).SelectMany(i => new[]
            {
                $"INSERT INTO \"ubt_TaskFts\" (rowid, \"Title\") VALUES ({i}, 'title {i}')", $"INSERT INTO \"mem_Plain\" (\"Body\") VALUES ('body {i}')",
            }),
            // an FTS4 table is no FTS5 one: a table named like its shadow stays guarded; ubt_TaskFts declares content= and has no _content, so one of that name is data
            "CREATE VIRTUAL TABLE \"old_Fts\" USING fts4(\"Body\")", "CREATE TABLE \"old_Fts_data\" (\"x\")", "INSERT INTO \"old_Fts_data\" VALUES (1)",
            "CREATE TABLE \"ubt_TaskFts_content\" (\"x\")", "INSERT INTO \"ubt_TaskFts_content\" VALUES (1)",
        ];
        var before = world.SchemaOf(fts);
        var cases = new List<(string[] Sql, string Table)>
        {
            (["INSERT INTO \"ubt_TaskFts\" (\"ubt_TaskFts\") VALUES ('optimize')", Optimize], "table ubt_TaskFts_data"),
            (["INSERT INTO \"mem_Plain\" (\"mem_Plain\") VALUES ('rebuild')"], "table mem_Plain_data"),
            (["DELETE FROM \"sqlite_sequence\" WHERE \"name\" = 'mem_Root'"], "table sqlite_sequence"),
        };
        cases.AddRange(new[] { "data", "idx", "docsize", "config" }.Select(s => (new[] { $"DELETE FROM \"ubt_TaskFts_{s}\"" }, $"table ubt_TaskFts_{s}")));
        foreach (var (sql, table) in cases)
        {
            var expected = world.SchemaOf([.. fts, .. sql]);
            Assert.True(RowsOf(expected, table) < RowsOf(before, table), $"{table} has fewer rows ({RowsOf(before, table)} -> {RowsOf(expected, table)})");
            Assert.Contains("nothing migrated", Passed(SchemaCheck.Check(expected, expected, before, false)), StringComparison.Ordinal);
        }

        // a source table losing a row beside them still fails
        var lost = world.SchemaOf([.. fts, Optimize, "DELETE FROM \"mem_Root\""]);
        var reason = Refused(SchemaCheck.Check(lost, lost, before, false));
        Assert.Contains("changed: table mem_Root (rows 1 -> 0)", reason, StringComparison.Ordinal);
        Assert.DoesNotContain("mem_Plain", reason, StringComparison.Ordinal);

        // guarded: any <vtab>_content, and a table beside a virtual table that is not FTS5
        foreach (var (sql, line) in new[]
                 {
                     ("DELETE FROM \"mem_Plain\" WHERE rowid = 1", "changed: table mem_Plain_content (rows 6 -> 5)"),
                     ("DELETE FROM \"ubt_TaskFts_content\"", "changed: table ubt_TaskFts_content (rows 1 -> 0)"),
                     ("DELETE FROM \"old_Fts_data\"", "changed: table old_Fts_data (rows 1 -> 0)"),
                 })
        {
            var expected = world.SchemaOf([.. fts, sql]);
            Assert.Contains(line, Refused(SchemaCheck.Check(expected, expected, before, false)), StringComparison.Ordinal);
        }
    }

    private static long RowsOf(SchemaSnapshot snapshot, string table)
    {
        return Assert.IsType<TableEntry>(snapshot[table]).Rows;
    }
}
