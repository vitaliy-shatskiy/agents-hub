using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Core;
using AgentsHub.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     A database of an older hub, with a row in every logged table, still verifies after the later migrations. One case
///     per migration step, so a new migration is covered without a new test.
/// </summary>
public sealed class MigrationLogTests : IDisposable
{
    private static readonly HubFeatures All = new(true, true, true, true);
    private readonly HubDbOptions _db;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));

    public MigrationLogTests()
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

    /// <summary>Every context with every migration as the last one applied.</summary>
    public static TheoryData<string, string> Steps()
    {
        var data = new TheoryData<string, string>();
        foreach (var module in HubModules.Contexts(All))
        {
            using var db = module.Model();
            foreach (var migration in db.Database.GetMigrations())
                data.Add(db.GetType().Name, migration);
        }

        return data;
    }

    /// <summary>A model change merged without its migration fails here.</summary>
    [Fact]
    public void EveryContext_ModelHasNoPendingChanges()
    {
        var seen = new List<string>();
        foreach (var module in HubModules.Contexts(All))
        {
            using var db = module.Model();
            seen.Add(db.GetType().Name);
            Assert.False(db.Database.HasPendingModelChanges(),
                $"{db.GetType().Name}: the model differs from its last migration");
        }

        Assert.Contains("SiteDbContext", seen, StringComparer.Ordinal);
        Assert.Contains("AtlasDbContext", seen, StringComparer.Ordinal);
        Assert.Contains("GraphDbContext", seen, StringComparer.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Steps))]
    public async Task OlderDatabase_EveryLoggedTableFilled_VerifiesAfterTheStart(string context, string lastApplied)
    {
        await CreateOlderAsync(context, lastApplied);

        await StartAsync();

        var backup = await BackupAsync();
        Assert.True(backup.Verified, string.Join("; ", backup.Problems));
    }

    [Fact]
    public async Task OlderDatabase_ARowEditedWithoutALogRow_StillFailsAfterTheStart()
    {
        // the index lines get a column in the next migration; this row also changed without a log row
        await CreateOlderAsync("MemoryDbContext", "20261007183842_BackFlowHeldOrg");
        await ExecuteAsync("UPDATE mem_IndexLine SET Revision = 7 WHERE Id = 1");

        await StartAsync();

        var backup = await BackupAsync();
        Assert.False(backup.Verified);
        Assert.Equal(["log: index-line #1 differs from its last log row"], backup.Problems);
    }

    [Fact]
    public async Task MigratedDatabase_ANewColumnEditedWithoutALogRow_FailsAfterARestart()
    {
        await CreateOlderAsync("MemoryDbContext", "20261007183842_BackFlowHeldOrg");
        await StartAsync();
        await ExecuteAsync("UPDATE mem_IndexLine SET IndexName = 'drift' WHERE Id = 1");

        await StartAsync();

        var backup = await BackupAsync();
        Assert.False(backup.Verified);
        Assert.Equal(["log: index-line #1 differs from its last log row"], backup.Problems);
    }

    /// <summary>
    ///     Set <c>AGHUB_MIGRATION_CHECK_DB</c> to a copy of a hub file (migrated in place: never a live file or a backup).
    /// </summary>
    [Fact]
    public async Task RealCopy_MigratedByThisBuild_Verifies()
    {
        var path = Environment.GetEnvironmentVariable("AGHUB_MIGRATION_CHECK_DB");
        Assert.SkipWhen(string.IsNullOrEmpty(path), "AGHUB_MIGRATION_CHECK_DB is not set");
        var db = new HubDbOptions { Path = path };

        await new HubMigration(db, All).StartingAsync(Ct);

        var tables = HubModules.BackupTables(All);
        var backup = await HubBackup.CreateAsync(db, Path.Combine(_root, "backup"), tables.Logged, tables.Required,
            TimeProvider.System, Ct);
        Assert.True(backup.Verified, string.Join("; ", backup.Problems));
    }

    /// <summary><paramref name="context" /> migrated up to <paramref name="lastApplied" />, then one row per logged table.</summary>
    private async Task CreateOlderAsync(string context, string lastApplied)
    {
        await HubDb.MigrateAsync(_db, [], (_, _) => Task.CompletedTask,
            (_, _) => Task.FromResult<IReadOnlyList<string>>([]), Ct);
        await using var c = HubDb.Open(_db, false);
        foreach (var module in HubModules.Contexts(All))
        {
            await using var db = module.Open(c);
            await db.GetService<IMigrator>().MigrateAsync(string.Equals(db.GetType().Name, context, StringComparison.Ordinal) ? lastApplied : null, Ct);
        }

        await SeedAsync(c, HubModules.BackupTables(All).Logged);
    }

    private Task StartAsync()
    {
        return new HubMigration(_db, All).StartingAsync(Ct);
    }

    private Task<BackupResult> BackupAsync()
    {
        var tables = HubModules.BackupTables(All);
        return HubBackup.CreateAsync(_db, Path.Combine(_root, "backup"), tables.Logged, tables.Required,
            TimeProvider.System, Ct);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var c = HubDb.Open(_db, false);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        Assert.Equal(1, await cmd.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>
    ///     Row 1 of every logged table, each column filled by its declared type (the first value of an <c>IN</c> check), with
    ///     its <c>create</c> log row.
    /// </summary>
    internal static async Task SeedAsync(SqliteConnection c, IReadOnlyDictionary<string, string> logged)
    {
        await RunAsync(c, "PRAGMA foreign_keys=OFF");
        foreach (var (entity, table) in logged.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            var sql = await ScalarAsync(c, "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = $name",
                table);
            if (sql is not string create)
                continue; // a table of a later migration
            var values = new List<(string Name, object Value)>();
            await using (var info = c.CreateCommand())
            {
                info.CommandText = "SELECT name, type FROM pragma_table_info($name)";
                info.Parameters.AddWithValue("$name", table);
                await using var r = await info.ExecuteReaderAsync(Ct);
                while (await r.ReadAsync(Ct))
                    values.Add((r.GetString(0), ValueFor(r.GetString(0), r.GetString(1), create)));
            }

            // a check over two integer columns (a link's ends differ): the next integer column gets 2 until the row is accepted
            var integers = values.Select((v, i) => (v, i)).Where(x => x.v.Value is long && !string.Equals(x.v.Name, "Id", StringComparison.Ordinal))
                .Select(x => x.i).ToList();
            var next = 0;
            while (!await InsertAsync(c, table, values))
            {
                Assert.True(next < integers.Count, $"{table}: no seed row passes its checks");
                values[integers[next]] = (values[integers[next]].Name, 2L);
                next++;
            }

            var after = JsonSerializer.Serialize(
                values.ToDictionary(v => JsonNamingPolicy.CamelCase.ConvertName(v.Name), v => v.Value, StringComparer.Ordinal));
            await using var log = c.CreateCommand();
            log.CommandText = """
                              INSERT INTO log_Change (At, Entity, EntityId, Op, After, Changed, Session, Account, Model, Agent, Tokens, OrgId, ProjectId)
                              VALUES (1, $entity, 1, 'create', $after, NULL, NULL, NULL, NULL, 'owner', NULL, $org, $project)
                              """;
            log.Parameters.AddWithValue("$entity", entity);
            log.Parameters.AddWithValue("$after", after);
            log.Parameters.AddWithValue("$org", values.FirstOrDefault(v => string.Equals(v.Name, "OrgId", StringComparison.Ordinal)).Value ?? DBNull.Value);
            log.Parameters.AddWithValue("$project",
                values.FirstOrDefault(v => string.Equals(v.Name, "ProjectId", StringComparison.Ordinal)).Value ?? DBNull.Value);
            await log.ExecuteNonQueryAsync(Ct);
        }

        await RunAsync(c, "PRAGMA foreign_keys=ON");
    }

    /// <returns>False when a CHECK constraint refused the row.</returns>
    private static async Task<bool> InsertAsync(SqliteConnection c, string table,
        List<(string Name, object Value)> values)
    {
        await using var insert = c.CreateCommand();
        insert.CommandText =
            $"INSERT INTO \"{table}\" ({string.Join(", ", values.Select(v => $"\"{v.Name}\""))}) VALUES ({string.Join(", ", values.Select((_, i) => $"$p{i}"))})";
        for (var i = 0; i < values.Count; i++)
            insert.Parameters.AddWithValue($"$p{i}", values[i].Value);
        try
        {
            await insert.ExecuteNonQueryAsync(Ct);
            return true;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19 &&
                                         ex.Message.Contains("CHECK constraint failed", StringComparison.Ordinal))
        {
            return false;
        }
    }

    private static object ValueFor(string column, string type, string createSql)
    {
        return type.ToUpperInvariant() switch
        {
            var t when t.Contains("INT", StringComparison.Ordinal) => 1L,
            "REAL" => 1.0,
            "BLOB" => new byte[] { 1 },
            _ => InCheck(column).Match(createSql) is { Success: true } m ? m.Groups[1].Value : "x"
        };
    }

    private static Regex InCheck(string column)
    {
        return new Regex($@"(?<![\w""]){Regex.Escape(column)}""?\s+IN\s*\(\s*'([^']*)'", RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
    }

    private static async Task<object?> ScalarAsync(SqliteConnection c, string sql, string name)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$name", name);
        return await cmd.ExecuteScalarAsync(Ct);
    }

    private static async Task RunAsync(SqliteConnection c, string sql)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(Ct);
    }
}
