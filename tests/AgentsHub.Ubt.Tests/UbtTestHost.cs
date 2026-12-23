using System.Text.RegularExpressions;
using AgentsHub.Ubt.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Ubt.Tests;

public sealed partial class UbtTestHost : IAsyncDisposable
{
    private UbtTestHost(TempHubDb db)
    {
        Db = db;
        Ubt = new UbtService(db.Writer, db.Reader, db.Time);
    }

    public static DerivedSpec Fts { get; } = new(FtsSchema.EnsureAsync, FtsSchema.MissingAsync);

    public TempHubDb Db { get; }
    public IUbtService Ubt { get; private set; }

    public static HubContextSpec UbtContext { get; } = HubContextSpec.For<UbtDbContext>(o => new UbtDbContext(o), true);

    public int Refusals { get; private set; }

    public ValueTask DisposeAsync()
    {
        return Db.DisposeAsync();
    }

    public static async Task<UbtTestHost> CreateAsync(FakeTimeProvider? time = null)
    {
        return new UbtTestHost(await TempHubDb.CreateAsync([UbtContext], time, Fts));
    }

    public async Task<ProjectView> SeedAsync()
    {
        var org = await Ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner, CancellationToken.None);
        return await Ubt.CreateProjectAsync(org, "DM", "Demo Project", ChangeContext.Owner, CancellationToken.None);
    }

    public Task<IReadOnlyList<ChangeRow>> LogAsync()
    {
        return Db.LogAsync();
    }

    public async Task ExecAsync(string sql)
    {
        await using var conn = HubDb.Open(Db.Options, false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task RestartAsync()
    {
        await Db.RestartAsync();
        Ubt = new UbtService(Db.Writer, Db.Reader, Db.Time);
    }

    public async Task<IReadOnlyList<string>> FtsMissingAsync()
    {
        await using var conn = HubDb.Open(Db.Options, true);
        return await FtsSchema.MissingAsync(conn, CancellationToken.None);
    }

    /// <summary>What EF does for a change SQLite cannot <c>ALTER</c>: copy into <c>ef_temp_*</c>, drop the table with foreign keys off, rename the copy back, recreate the indexes. Triggers on the table are lost.</summary>
    public async Task RebuildTableLikeEfAsync(string table)
    {
        await using var conn = HubDb.Open(Db.Options, false);
        var ddl = await ScalarTextAsync(conn, "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = $name",
            table);
        var indexes = await TextsAsync(conn,
            "SELECT sql FROM sqlite_master WHERE type = 'index' AND tbl_name = $name AND sql IS NOT NULL", table);
        var columns = string.Join(", ",
            (await TextsAsync(conn, "SELECT name FROM pragma_table_info($name)", table)).Select(c => $"\"{c}\""));
        var temp = "ef_temp_" + table;
        await RunAsync(conn, CreateTableName().Replace(ddl, $"CREATE TABLE \"{temp}\"", 1));
        await RunAsync(conn, $"INSERT INTO \"{temp}\" ({columns}) SELECT {columns} FROM \"{table}\"");
        await RunAsync(conn, "PRAGMA foreign_keys = 0");
        await RunAsync(conn, $"BEGIN; DROP TABLE \"{table}\"; ALTER TABLE \"{temp}\" RENAME TO \"{table}\"; COMMIT;");
        await RunAsync(conn, "PRAGMA foreign_keys = 1");
        foreach (var index in indexes)
            await RunAsync(conn, index);
    }

    public async Task InsertTaskRowRawAsync(long number, string title)
    {
        await using var conn = HubDb.Open(Db.Options, false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
                          INSERT INTO ubt_Task (OrgId, ProjectId, Number, Type, Title, Status, IsBlocked, Priority, CreatedAt, UpdatedAt, Revision)
                          SELECT OrgId, Id, $number, 'Task', $title, 'open', 0, 'P2', 0, 0, 1 FROM ubt_Project WHERE Key = 'DM'
                          """;
        cmd.Parameters.AddWithValue("$number", number);
        cmd.Parameters.AddWithValue("$title", title);
        Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
    }

    public async Task<IReadOnlyList<string>> VerifyLogAsync()
    {
        await using var conn = HubDb.Open(Db.Options, true);
        await using var tx = conn.BeginTransaction(true);
        return await LogVerifier.VerifyAsync(conn, LoggedTables(), CancellationToken.None);
    }

    public async Task TryAsync(Func<Task> command)
    {
        try
        {
            await command();
        }
        catch (Exception ex) when (ex is NotFoundException or RefusedException or LinkCycleException
                                       or ConcurrencyConflictException)
        {
            Refusals++;
        }
    }

    public static Dictionary<string, string> LoggedTables()
    {
        using var db =
            new UbtDbContext(new DbContextOptionsBuilder<UbtDbContext>().UseSqlite("Data Source=:memory:").Options);
        return LogVerifier.LoggedTables(db);
    }

    private static async Task RunAsync(SqliteConnection conn, string sql)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<string> ScalarTextAsync(SqliteConnection conn, string sql, string name)
    {
        return (await TextsAsync(conn, sql, name)).Single();
    }

    private static async Task<List<string>> TextsAsync(SqliteConnection conn, string sql, string name)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$name", name);
        await using var r = await cmd.ExecuteReaderAsync();
        var texts = new List<string>();
        while (await r.ReadAsync())
            texts.Add(r.GetString(0));
        return texts;
    }

    [GeneratedRegex(@"^CREATE TABLE ""?\w+""?")]
    private static partial Regex CreateTableName();
}