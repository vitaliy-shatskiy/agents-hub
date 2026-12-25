using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using AgentsHub.Core;
using AgentsHub.Storage;
using AgentsHub.Ubt.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     A rollback runs the previous build on the database this build migrated: its model (the one before each context's
///     newest migration) must still find every column it maps and every column it does not know must take a value
///     without it. Older builds are not supported.
/// </summary>
public sealed class RollbackSchemaTests : IDisposable
{
    private static readonly HubFeatures All = new(true, true, true, true);
    private readonly HubDbOptions _db;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));

    public RollbackSchemaTests()
    {
        NoDiskFlush.Apply();
        Directory.CreateDirectory(_root);
        _db = new HubDbOptions { Path = Path.Combine(_root, "hub.db") };
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        HubDbFiles.DeleteTree(_root);
    }

    /// <summary>Every context with the migration before its newest; a context with one migration has none.</summary>
    public static TheoryData<string, string> PreviousModels()
    {
        var data = new TheoryData<string, string>();
        foreach (var (context, migrations) in Migrations())
            if (migrations.Count > 1)
                data.Add(context, MigrationId(migrations[^2]));
        return data;
    }

    [Fact]
    public void PreviousModels_CoverEveryMigratedContext()
    {
        var migrations = Migrations();
        var contexts = new List<string> { "StorageDbContext" };
        foreach (var module in HubModules.Contexts(All))
        {
            using var db = module.Model();
            contexts.Add(db.GetType().Name);
            Assert.Equal(db.Database.GetMigrations(), migrations[db.GetType().Name].Select(MigrationId), StringComparer.Ordinal);
        }

        Assert.Equal(contexts.Order(StringComparer.Ordinal), migrations.Keys.Order(StringComparer.Ordinal));
        Assert.Contains("20261009174855_LogWriteId", migrations["StorageDbContext"].Select(MigrationId), StringComparer.Ordinal);
    }

    [Theory]
    [MemberData(nameof(PreviousModels))]
    public async Task PreviousModel_ReadsAndInsertsOnTheMigratedSchema(string context, string migration)
    {
        await MigratedAsync();

        await using var c = HubDb.Open(_db, true);
        var problems = new List<string>();
        foreach (var (table, columns) in Tables(Model(context, migration)))
            problems.AddRange(await CompareAsync(c, table, columns));

        Assert.True(problems.Count == 0,
            $"{context} as of {migration}, on the schema this build migrated: {string.Join("; ", problems)}");
    }

    /// <summary>The previous build reads and writes the migrated database; this build then starts on it and verifies.</summary>
    [Fact]
    public async Task PreviousBuild_OpensReadsWritesATaskAndReadsTheChangeLog()
    {
        await MigratedAsync();
        var logged = HubModules.BackupTables(All).Logged;
        await using (var seed = HubDb.Open(_db, false))
        {
            await MigrationLogTests.SeedAsync(seed, logged);
        }

        var ubt = Tables(Previous("UbtDbContext"));
        var memory = Tables(Previous("MemoryDbContext"));
        var storage = Tables(Previous("StorageDbContext"));
        var taskEntity = logged.Single(x => string.Equals(x.Value, "ubt_Task", StringComparison.Ordinal)).Key;

        await using (var c = HubDb.Open(_db, false))
        {
            var tasks = await SelectAsync(c, "ubt_Task", ubt["ubt_Task"]);
            var task = Assert.Single(tasks);
            Assert.Single(await SelectAsync(c, "mem_Fact", memory["mem_Fact"]));

            // a second task: the first one's values, its own id and number, no external key
            var row = ubt["ubt_Task"]
                .ToDictionary(x => x.Name, x => x.Nullable ? null : task[x.Name], StringComparer.Ordinal);
            row["Id"] = 2L;
            row["Number"] = 2L;
            row["Title"] = "written by the previous build";
            var after = JsonSerializer.Serialize(row.ToDictionary(x => JsonNamingPolicy.CamelCase.ConvertName(x.Key),
                x => x.Value, StringComparer.Ordinal));
            var log = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["At"] = 2L, ["Entity"] = taskEntity, ["EntityId"] = 2L, ["Op"] = "create", ["After"] = after,
                ["Agent"] = "owner",
                ["OrgId"] = task["OrgId"], ["ProjectId"] = task["ProjectId"]
            };
            await using (var tx = (SqliteTransaction)await c.BeginTransactionAsync(Ct))
            {
                await InsertAsync(c, tx, "ubt_Task", row);
                await InsertAsync(c, tx, "log_Change", storage["log_Change"].Where(x => !string.Equals(x.Name, "Seq", StringComparison.Ordinal))
                    .ToDictionary(x => x.Name, x => log.GetValueOrDefault(x.Name), StringComparer.Ordinal));
                await tx.CommitAsync(Ct);
            }

            Assert.Equal(2, (await SelectAsync(c, "ubt_Task", ubt["ubt_Task"])).Count);
            var changes = await SelectAsync(c, "log_Change", storage["log_Change"], ("Entity", taskEntity),
                ("EntityId", 2L));
            var change = Assert.Single(changes);
            Assert.Equal("create", change["Op"]);
            Assert.Equal(after, change["After"]);
        }

        await StartAsync(_db);
        var tables = HubModules.BackupTables(All);
        var backup = await HubBackup.CreateAsync(_db, Path.Combine(_root, "backup"), tables.Logged, tables.Required,
            TimeProvider.System, Ct);
        Assert.True(backup.Verified, string.Join("; ", backup.Problems));
    }

    /// <summary>
    ///     A newer build added columns to a logged table and wrote one; after the rollback this build's writes and backup
    ///     verify, while a write without a log row still fails it.
    /// </summary>
    [Theory]
    [InlineData(null, null, null)]
    [InlineData("UPDATE ubt_Task SET Level = 9 WHERE Id = 2", null, 2L)]
    [InlineData("UPDATE ubt_Task SET Extra = 'drift' WHERE Id = 1", null, 1L)]
    [InlineData("UPDATE ubt_Task SET Extra = 'drift' WHERE Id = 2", null, 2L)]
    [InlineData(null, "Title", 2L)]
    // a column this build maps, missing from its log row though its value is the default: still a defect, never relaxed
    [InlineData(null, "DueAt", 2L)]
    // a newer column falling back to an older value or the default is a write without a log row; the newest value is not
    [InlineData("UPDATE ubt_Task SET Extra = NULL WHERE Id = 1", null, 1L)]
    [InlineData("UPDATE ubt_Task SET Level = 3 WHERE Id = 1", null, 1L)]
    [InlineData("UPDATE ubt_Task SET Extra = 'drift' WHERE Id = 1; UPDATE ubt_Task SET Extra = 'newer' WHERE Id = 1",
        null, null)]
    [InlineData("UPDATE ubt_Task SET Level = 3 WHERE Id = 1; UPDATE ubt_Task SET Level = 4 WHERE Id = 1", null, null)]
    public async Task RolledBackBuild_WritesIntoATableANewerBuildWidened_ItsBackupVerifies(string? drift,
        string? notLogged, long? failing)
    {
        await DbTemplates.CopyToAsync(_db.Path, nameof(RolledBackAsync), RolledBackAsync);
        var (mine, taskEntity) = TaskTable();
        await using (var c = HubDb.Open(_db, false))
        {
            var task = Assert.Single(await SelectAsync(c, "ubt_Task", mine, ("Id", 1L)));
            var row = mine.ToDictionary(x => x.Name, x => x.Nullable ? null : task[x.Name], StringComparer.Ordinal);
            row["Id"] = 2L;
            row["Number"] = 2L;
            row["Title"] = "created after the rollback";
            await using (var tx = (SqliteTransaction)await c.BeginTransactionAsync(Ct))
            {
                await InsertAsync(c, tx, "ubt_Task", row);
                await tx.CommitAsync(Ct);
            }

            Assert.True(notLogged is null || mine.Any(x => string.Equals(x.Name, notLogged, StringComparison.Ordinal)));
            await LogAsync(c, taskEntity, 2, "create", [.. mine.Where(x => !string.Equals(x.Name, notLogged, StringComparison.Ordinal))]);
            if (drift is not null)
                await ExecAsync(c, drift);
        }

        var backup = await BackupService.Create(new BackupOptions(Path.Combine(_root, "backup"), TimeSpan.FromHours(1)),
            _db,
            TimeProvider.System, All)(Ct);

        string[] expected = failing is null ? [] : [$"log: {taskEntity} #{failing} differs from its last log row"];
        Assert.Equal(expected, backup.Problems);
        Assert.Equal(failing is null, backup.Verified);
        // the restore test and the preflight verb check a copy the same way
        var tables = HubModules.BackupTables(All);
        Assert.Equal(expected, await HubBackup.VerifyCopyAsync(_db, tables.Logged, tables.Required, tables.Mapped, Ct));
    }

    /// <summary>The task table of this build, and the entity its log rows name.</summary>
    private static (List<Column> Columns, string Entity) TaskTable()
    {
        using var ubt = HubModules.Contexts(All)[0].Model();
        return (Tables(Assert.IsType<UbtDbContext>(ubt).Model)["ubt_Task"],
            HubModules.BackupTables(All).Logged
                .Single(x => string.Equals(x.Value, "ubt_Task", StringComparison.Ordinal)).Key);
    }

    /// <summary>A database a newer build widened and wrote, back on this build, which updated the seeded row.</summary>
    private static async Task RolledBackAsync(HubDbOptions db)
    {
        await StartAsync(db);
        await using (var seed = HubDb.Open(db, false))
        {
            await MigrationLogTests.SeedAsync(seed, HubModules.BackupTables(All).Logged);
        }

        var (mine, taskEntity) = TaskTable();
        List<Column> newer = [.. mine, new("Extra", "TEXT", true), new("Level", "INTEGER", false)];

        await using (var c = HubDb.Open(db, false))
        {
            // the newer build: its migration, its start's schema row for the task, its write of a newer column
            await ExecAsync(c, "ALTER TABLE ubt_Task ADD COLUMN \"Extra\" TEXT NULL");
            await ExecAsync(c, "ALTER TABLE ubt_Task ADD COLUMN \"Level\" INTEGER NOT NULL DEFAULT 3");
            await LogAsync(c, taskEntity, 1, LogSchemaSync.Op, newer);
            await ExecAsync(c, "UPDATE ubt_Task SET Extra = 'newer', Level = 4, Revision = Revision + 1 WHERE Id = 1");
            await LogAsync(c, taskEntity, 1, "update", newer);
        }

        // after the rollback: this build's update leaves the newer columns and its insert leaves their defaults
        await StartAsync(db);
        await using (var c = HubDb.Open(db, false))
        {
            await ExecAsync(c,
                "UPDATE ubt_Task SET Title = 'updated after the rollback', Revision = Revision + 1 WHERE Id = 1");
            await LogAsync(c, taskEntity, 1, "update", mine);
        }
    }

    /// <summary>
    ///     The newer build's start after a rollback logs a column that still holds what the log last said; one written without
    ///     a log row is not logged, so the write is not laundered, and the backup check reports it.
    /// </summary>
    [Theory]
    [InlineData(null, 1, new string[0])]
    [InlineData("UPDATE t_Thing SET Extra = 'x' WHERE Id = 1", 0,
        new[] { "thing #1: extra not in log, row=\"x\"", "thing #1: level not in log, row=3" })]
    [InlineData("UPDATE t_Thing SET Level = 5 WHERE Id = 1", 0,
        new[] { "thing #1: extra not in log, row=null", "thing #1: level not in log, row=5" })]
    public async Task NewerBuildStart_ANewColumnChangedWhileRolledBack_IsReportedNotLogged(string? unlogged,
        int appended, string[] expected)
    {
        await HubDb.MigrateAsync(_db, [], (_, _) => Task.CompletedTask,
            (_, _) => Task.FromResult<IReadOnlyList<string>>([]), Ct);
        await using var c = HubDb.Open(_db, false);
        await ExecAsync(c,
            "CREATE TABLE t_Thing (Id INTEGER PRIMARY KEY, Revision INTEGER NOT NULL, Title TEXT NOT NULL, Extra TEXT NULL, "
            + "Level INTEGER NOT NULL DEFAULT 3)");
        await ExecAsync(c, "INSERT INTO t_Thing (Id, Revision, Title) VALUES (1, 2, 'a')");
        // this build's last log row of it: the columns it maps
        await ExecAsync(c, """
                           INSERT INTO log_Change (At, Entity, EntityId, Op, After, Agent, OrgId, ProjectId)
                           VALUES (1, 'thing', 1, 'update', '{"id":1,"revision":2,"title":"a"}', 'owner', 1, 1)
                           """);
        if (unlogged is not null)
            await ExecAsync(c, unlogged);

        await using var newer = new ThingContext(c);
        Assert.Equal(appended, await LogSchemaSync.AppendAsync(c, newer.Model, TimeProvider.System, Ct));

        Assert.Equal(expected,
            await LogVerifier.VerifyAsync(c, LogVerifier.LoggedTables(newer), LogVerifier.MappedColumns(newer), Ct));
    }

    /// <summary>Two modules mapping one logged table add their columns up.</summary>
    [Fact]
    public void AddMapped_ATableTwoModulesMap_UnionsTheirColumns()
    {
        var mapped = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);

        HubModules.AddMapped(mapped, "t", new HashSet<string>(StringComparer.Ordinal) { "A", "B" });
        HubModules.AddMapped(mapped, "t", new HashSet<string>(StringComparer.Ordinal) { "B", "C" });
        HubModules.AddMapped(mapped, "u", new HashSet<string>(StringComparer.Ordinal) { "D" });

        Assert.Equal(["A", "B", "C"], mapped["t"].Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(["D"], mapped["u"], StringComparer.Ordinal);
    }

    /// <summary>A log row holding the columns as stored, camelCase.</summary>
    private static async Task LogAsync(SqliteConnection c, string entity, long id, string op, List<Column> columns)
    {
        List<Column> read =
        [
            .. columns,
            .. new[] { "OrgId", "ProjectId" }.Where(n => columns.All(x => !string.Equals(x.Name, n, StringComparison.Ordinal)))
                .Select(n => new Column(n, "", false))
        ];
        var row = Assert.Single(await SelectAsync(c, "ubt_Task", read, ("Id", id)));
        var after = JsonSerializer.Serialize(columns.ToDictionary(x => JsonNamingPolicy.CamelCase.ConvertName(x.Name),
            x => row[x.Name], StringComparer.Ordinal));
        await using var log = c.CreateCommand();
        log.CommandText = """
                          INSERT INTO log_Change (At, Entity, EntityId, Op, After, Agent, OrgId, ProjectId)
                          VALUES (2, $entity, $id, $op, $after, 'owner', $org, $project)
                          """;
        log.Parameters.AddWithValue("$entity", entity);
        log.Parameters.AddWithValue("$id", id);
        log.Parameters.AddWithValue("$op", op);
        log.Parameters.AddWithValue("$after", after);
        log.Parameters.AddWithValue("$org", row["OrgId"] ?? DBNull.Value);
        log.Parameters.AddWithValue("$project", row["ProjectId"] ?? DBNull.Value);
        Assert.Equal(1, await log.ExecuteNonQueryAsync(Ct));
    }

    private static async Task ExecAsync(SqliteConnection c, string sql)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>The database this build migrated: a copy of the run's template.</summary>
    private Task MigratedAsync()
    {
        return DbTemplates.CopyToAsync(_db.Path, All, StartAsync);
    }

    private static Task StartAsync(HubDbOptions db)
    {
        return new HubMigration(db, All).StartingAsync(Ct);
    }

    /// <summary>By context name, oldest first, read from the <c>[Migration]</c> classes as EF finds them.</summary>
    private static Dictionary<string, List<Type>> Migrations()
    {
        var assemblies = new HashSet<Assembly> { typeof(HubDb).Assembly };
        foreach (var module in HubModules.Contexts(All))
        {
            using var db = module.Model();
            assemblies.Add(db.GetType().Assembly);
        }

        return assemblies.SelectMany(a => a.GetTypes())
            .Where(t => t.IsSubclassOf(typeof(Migration)) && t.GetCustomAttribute<MigrationAttribute>() is not null)
            .GroupBy(t => t.GetCustomAttribute<DbContextAttribute>()!.ContextType.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderBy(MigrationId, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
    }

    private static string MigrationId(Type migration)
    {
        return migration.GetCustomAttribute<MigrationAttribute>()!.Id;
    }

    /// <summary>The model right after <paramref name="migration" />.</summary>
    private static IModel Model(string context, string migration)
    {
        return ((Migration)Activator.CreateInstance(Migrations()[context].Single(t => string.Equals(MigrationId(t), migration, StringComparison.Ordinal)))!)
            .TargetModel;
    }

    /// <summary>The model as of the migration before the newest.</summary>
    private static IModel Previous(string context)
    {
        return Model(context, MigrationId(Migrations()[context][^2]));
    }

    private static Dictionary<string, List<Column>> Tables(IModel model)
    {
        var tables = new Dictionary<string, List<Column>>(StringComparer.Ordinal);
        foreach (var type in model.GetEntityTypes())
        {
            if (type.GetTableName() is not { } table)
                continue;
            var store = StoreObjectIdentifier.Table(table, type.GetSchema());
            if (!tables.TryGetValue(table, out var columns))
            {
                columns = [];
                tables[table] = columns;
            }

            foreach (var p in type.GetProperties())
                if (p.GetColumnName(store) is { } name && columns.All(x => !string.Equals(x.Name, name, StringComparison.Ordinal)))
                    columns.Add(new Column(name, p.GetColumnType(store), p.IsColumnNullable(store)));
        }

        return tables;
    }

    /// <summary>What a build with these columns would trip over in the database.</summary>
    private static async Task<List<string>> CompareAsync(SqliteConnection c, string table, List<Column> columns)
    {
        var now = new Dictionary<string, (string Type, bool NotNull, bool Default)>(StringComparer.Ordinal);
        await using (var info = c.CreateCommand())
        {
            info.CommandText = "SELECT name, type, \"notnull\", dflt_value IS NOT NULL FROM pragma_table_xinfo($t)";
            info.Parameters.AddWithValue("$t", table);
            await using var r = await info.ExecuteReaderAsync(Ct);
            while (await r.ReadAsync(Ct))
                now[r.GetString(0)] = (r.GetString(1), r.GetInt64(2) != 0, r.GetBoolean(3));
        }

        if (now.Count == 0)
            return [$"table {table} missing"];
        var problems = new List<string>();
        foreach (var column in columns)
            if (!now.TryGetValue(column.Name, out var found))
                problems.Add($"column {table}.{column.Name} missing");
            else if (!string.Equals(found.Type, column.Type, StringComparison.OrdinalIgnoreCase))
                problems.Add($"column {table}.{column.Name} {column.Type} -> {found.Type}");
            else if (column.Nullable == found.NotNull)
                problems.Add(
                    $"column {table}.{column.Name} {(column.Nullable ? "NULL-able -> NOT NULL" : "NOT NULL -> NULL-able")}");
        foreach (var (name, found) in now)
            if (columns.All(x => !string.Equals(x.Name, name, StringComparison.Ordinal)) && found.NotNull && !found.Default)
                problems.Add($"column {table}.{name} NOT NULL without a default: the previous build's insert fails");
        if (problems.Count == 0)
            await SelectAsync(c, table, columns);
        return problems;
    }

    private static async Task<List<Dictionary<string, object?>>> SelectAsync(SqliteConnection c, string table,
        List<Column> columns,
        params (string Column, object Value)[] equal)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText =
            $"SELECT {string.Join(", ", columns.Select(x => $"\"{x.Name}\""))} FROM \"{table}\" WHERE 1 = 1"
            + string.Concat(equal.Select((x, i) => $" AND \"{x.Column}\" = $w{i}"));
        for (var i = 0; i < equal.Length; i++)
            cmd.Parameters.AddWithValue($"$w{i}", equal[i].Value);
        await using var r = await cmd.ExecuteReaderAsync(Ct);
        var rows = new List<Dictionary<string, object?>>();
        while (await r.ReadAsync(Ct))
            rows.Add(columns.Select((x, i) => (x.Name, Value: r.IsDBNull(i) ? null : r.GetValue(i)))
                .ToDictionary(x => x.Name, x => x.Value, StringComparer.Ordinal));
        return rows;
    }

    private static async Task InsertAsync(SqliteConnection c, SqliteTransaction tx, string table,
        Dictionary<string, object?> row)
    {
        await using var insert = c.CreateCommand();
        insert.Transaction = tx;
        var names = row.Keys.ToList();
        insert.CommandText =
            $"INSERT INTO \"{table}\" ({string.Join(", ", names.Select(n => $"\"{n}\""))}) VALUES ({string.Join(", ", names.Select((_, i) => $"$p{i}"))})";
        for (var i = 0; i < names.Count; i++)
            insert.Parameters.AddWithValue($"$p{i}", row[names[i]] ?? DBNull.Value);
        Assert.Equal(1, await insert.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>The newer build's model of <c>t_Thing</c>.</summary>
    private sealed class ThingContext(SqliteConnection c)
        : DbContext(new DbContextOptionsBuilder<ThingContext>().UseSqlite(c).Options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>(e =>
            {
                e.ToTable("t_Thing");
                e.Property(x => x.Id).ValueGeneratedNever();
            });
        }
    }

    // EF creates it
    [SuppressMessage("Performance", "CA1812", Justification = "instantiated by EF")]
    [LogEntity("thing")]
    internal sealed class Thing : ILogged
    {
        public string Title { get; set; } = "";
        public string? Extra { get; set; }
        public long Level { get; set; }
        public long Id { get; set; }
        public long Revision { get; set; }
    }

    private sealed record Column(string Name, string Type, bool Nullable);
}
