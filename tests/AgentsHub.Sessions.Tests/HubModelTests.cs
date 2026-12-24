using System.Reflection;
using System.Text.RegularExpressions;
using AgentsHub.Sessions.Persistence;
using AgentsHub.Ubt.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AgentsHub.Sessions.Tests;

public class HubModelTests
{
    private static IEnumerable<(DbContext Db, string Prefix)> Modules()
    {
        yield return (
            new UbtDbContext(new DbContextOptionsBuilder<UbtDbContext>().UseSqlite("Data Source=:memory:").Options),
            "ubt_");
        yield return (
            new SessionsDbContext(new DbContextOptionsBuilder<SessionsDbContext>().UseSqlite("Data Source=:memory:")
                .Options), "sess_");
    }

    private static List<string> Offenders(Func<IEntityType, IEnumerable<string>> check)
    {
        var offenders = new List<string>();
        foreach (var (db, _) in Modules())
            using (db)
            {
                offenders.AddRange(db.Model.GetEntityTypes().SelectMany(check));
            }

        return offenders;
    }

    // the interceptor logs and refuses hard deletes of ILogged entities only, so every module entity must be one, carry its log name and guard updates with its revision; derived rebuildable tables, the task vectors and the undo ledger are excepted
    [Fact]
    public void EveryModuleEntity_IsLogged_Named_AndRevisionIsItsConcurrencyToken()
    {
        var offenders = Offenders(t => t.ClrType == typeof(TaskEmbedding) || t.ClrType == typeof(UndoRecord)
            ? []
            : new[]
            {
                typeof(ILogged).IsAssignableFrom(t.ClrType) ? null : $"{t.ClrType.Name}: not ILogged",
                t.ClrType.GetCustomAttribute<LogEntityAttribute>() is null ? $"{t.ClrType.Name}: no [LogEntity]" : null,
                t.FindProperty(nameof(ILogged.Revision))?.IsConcurrencyToken == true
                    ? null
                    : $"{t.ClrType.Name}: Revision is not the concurrency token"
            }.OfType<string>());
        Assert.True(offenders.Count == 0, string.Join('\n', offenders));
    }

    [Fact]
    public void EveryModuleTable_CarriesItsModulePrefix()
    {
        var offenders = new List<string>();
        foreach (var (db, prefix) in Modules())
            using (db)
            {
                offenders.AddRange(db.Model.GetEntityTypes().Select(t => t.GetTableName()!)
                    .Where(n => !n.StartsWith(prefix, StringComparison.Ordinal)));
            }

        Assert.True(offenders.Count == 0, string.Join('\n', offenders));
    }

    private static IEnumerable<IProperty> Instants(IEntityType t)
    {
        return t.GetProperties().Where(p =>
            (Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType) is var c &&
            (c == typeof(DateTime) || c == typeof(DateTimeOffset)));
    }

    [Fact]
    public void EveryInstant_IsADateTimeOffset_StoredAsUnixMilliseconds()
    {
        var instants = Offenders(t => Instants(t).Select(p => $"{t.ClrType.Name}.{p.Name}"));
        var offenders = Offenders(t => Instants(t).Where(p => p.GetTypeMapping().Converter is not UnixMsConverter)
            .Select(p => $"{t.ClrType.Name}.{p.Name}: {p.ClrType.Name} not stored by {nameof(UnixMsConverter)}"));
        Assert.Contains("TaskItem.CreatedAt", instants);
        Assert.True(offenders.Count == 0, string.Join('\n', offenders));
    }

    private static int MigrationCount(Assembly a)
    {
        return a.GetTypes().Count(t => t.IsSubclassOf(typeof(Migration)));
    }

    [Fact]
    public async Task MigratedHub_HoldsOnlyPrefixedTables_AndOneHistoryTablePerContext()
    {
        await using var h = await SessionTestHost.CreateAsync();
        await using var conn = HubDb.Open(h.Db.Options, true);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name";
        var tables = new List<string>();
        await using (var r = await cmd.ExecuteReaderAsync(TestContext.Current.CancellationToken))
        {
            while (await r.ReadAsync(TestContext.Current.CancellationToken))
                tables.Add(r.GetString(0));
        }

        // __EFMigrationsLock: EF Core's own lock row while a context migrates (EF 9+ on SQLite), not a table of any module
        var stray = tables.Where(t =>
                !Regex.IsMatch(t, @"^((log|sys|ubt|sess)_\w+|__ef_(storage|ubt|sess)|__EFMigrationsLock|sqlite_\w+)\z"))
            .ToList();
        Assert.True(stray.Count == 0, string.Join('\n', stray));
        Assert.Equal(MigrationCount(typeof(HubDb).Assembly),
            await h.Db.ScalarAsync("SELECT count(*) FROM __ef_storage"));
        Assert.Equal(MigrationCount(typeof(UbtDbContext).Assembly),
            await h.Db.ScalarAsync("SELECT count(*) FROM __ef_ubt"));
        Assert.Equal(MigrationCount(typeof(SessionsDbContext).Assembly),
            await h.Db.ScalarAsync("SELECT count(*) FROM __ef_sess"));
        Assert.All([typeof(HubDb), typeof(UbtDbContext), typeof(SessionsDbContext)],
            t => Assert.True(MigrationCount(t.Assembly) > 0));
    }
}