using System.Globalization;
using AgentsHub.Memory.Tests;
using AgentsHub.Memory.Tests.Fixtures;
using Microsoft.Data.Sqlite;

[assembly: AssemblyFixture(typeof(FixtureWorld))]

namespace AgentsHub.Memory.Tests;

/// <summary>
/// Every card fixture but <c>mixed-endings.md</c>, imported once into templates that are never written after; each test takes its own copy (<see cref="CloneAsync" />).
/// The templates are built before the first test, so no test is charged for the import.
/// </summary>
public sealed class FixtureWorld : IAsyncLifetime
{
    private const string Mixed = "mixed-endings.md";

    /// <summary>The big card (3,253 facts): every pass over a copy holding it re-reads them, so tests of other cards use <see cref="CloneSmallAsync" />.</summary>
    public const string Big = "big-247k.md";

    private BackFlowHost? _small;
    private BackFlowHost? _template;

    public async ValueTask InitializeAsync()
    {
        var template = ImportAsync(Names(false));
        var small = ImportAsync([.. Names(false).Where(n => !string.Equals(n, Big, StringComparison.Ordinal))]);
        _template = await template;
        _small = await small;
    }

    public async ValueTask DisposeAsync()
    {
        if (_template is not null)
            await _template.DisposeAsync();
        if (_small is not null)
            await _small.DisposeAsync();
    }

    private BackFlowHost Template => _template ?? throw new InvalidOperationException("the fixture world is not built");

    private BackFlowHost Small => _small ?? throw new InvalidOperationException("the fixture world is not built");

    public static IReadOnlyList<string> Names(bool withMixed)
    {
        return
        [
            .. Directory.GetFiles(FixtureFiles.Directory, "*.md").Select(Path.GetFileName).OfType<string>()
                .Where(n => withMixed || !string.Equals(n, Mixed, StringComparison.Ordinal)).Order(StringComparer.Ordinal)
        ];
    }

    private static async Task<BackFlowHost> ImportAsync(IReadOnlyList<string> names)
    {
        var h = await BackFlowHost.CreateAsync(new Dictionary<string, string>(StringComparer.Ordinal));
        foreach (var name in names)
            File.Copy(Path.Combine(FixtureFiles.Directory, name), h.PathOf(name));
        await h.ImportAsync();
        return h;
    }

    public async Task<BackFlowHost> CloneAsync(bool withMixed)
    {
        var h = await CopyAsync(Template);
        if (withMixed)
        {
            File.Copy(Path.Combine(FixtureFiles.Directory, Mixed), h.PathOf(Mixed));
            await h.ImportAsync();
        }

        return h;
    }

    public async Task<BackFlowHost> CloneSmallAsync()
    {
        return await CopyAsync(Small);
    }

    private static async Task<BackFlowHost> CopyAsync(BackFlowHost template)
    {
        var h = await BackFlowHost.CreateAsync(new Dictionary<string, string>(StringComparer.Ordinal));
        foreach (var file in Directory.GetFiles(template.Root))
            File.Copy(file, h.PathOf(Path.GetFileName(file)));
        await using (var source = HubDb.Open(template.Db.Options, true))
        await using (var target = HubDb.Open(h.Db.Options, false))
        {
            source.BackupDatabase(target);
            MoveTree(target, Path.GetFileName(template.Tree), Path.GetFileName(h.Tree));
        }

        return h;
    }

    /// <summary>Rewrites every text value naming the template's tree, in every table but the full-text index's own, to name the copy's tree.</summary>
    private static void MoveTree(SqliteConnection db, string from, string to)
    {
        var columns = new List<(string Table, string Column)>();
        using (var list = db.CreateCommand())
        {
            list.CommandText = """
                               SELECT t.name, c.name FROM sqlite_master t, pragma_table_info(t.name) c
                               WHERE t.type = 'table' AND t.sql NOT LIKE 'CREATE VIRTUAL%' AND t.name NOT LIKE 'sqlite_%'
                                 AND NOT EXISTS (SELECT 1 FROM sqlite_master v WHERE v.type = 'table' AND v.sql LIKE 'CREATE VIRTUAL%' AND t.name LIKE v.name || '_%')
                               """;
            using var r = list.ExecuteReader();
            while (r.Read())
                columns.Add((r.GetString(0), r.GetString(1)));
        }

        var moved = 0;
        foreach (var (table, column) in columns)
        {
            using var move = db.CreateCommand();
            move.CommandText =
                $"UPDATE \"{table}\" SET \"{column}\" = replace(\"{column}\", $from, $to) WHERE typeof(\"{column}\") = 'text' AND instr(\"{column}\", $from) > 0";
            move.Parameters.AddWithValue("$from", from);
            move.Parameters.AddWithValue("$to", to);
            moved += move.ExecuteNonQuery();
            using var left = db.CreateCommand();
            left.CommandText =
                $"SELECT count(*) FROM \"{table}\" WHERE instr(lower(CAST(\"{column}\" AS TEXT)), lower($from)) > 0";
            left.Parameters.AddWithValue("$from", from);
            if (Convert.ToInt64(left.ExecuteScalar(), CultureInfo.InvariantCulture) != 0)
                throw new InvalidOperationException($"{table}.{column} still names the template's tree {from}");
        }

        // the template's directories and cards name its tree: nothing moved = the path form was missed, the copy would read the template
        if (moved == 0)
            throw new InvalidOperationException($"no value named the template's tree {from}");
    }
}