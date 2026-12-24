using AgentsHub.Atlas.Persistence;
using AgentsHub.Graph.Persistence;
using AgentsHub.Memory.Persistence;
using AgentsHub.Scheduling.Persistence;
using AgentsHub.Sessions.Persistence;
using AgentsHub.Site.Persistence;
using AgentsHub.Storage;
using AgentsHub.Ubt.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Core;

/// <summary>
///     The module switches of the machine config, each off unless <c>true</c>; all off applies no optional migration and
///     the <c>HubMemory</c> rpcs answer "not enabled on this hub".
///     <list type="bullet">
///         <item><c>Graph:Enabled</c> - the graph tables and <c>aghub graph</c>.</item>
///         <item><c>Memory:Enabled</c> - facts, memory, push rpcs; needs <c>Graph:Enabled</c>.</item>
///         <item><c>Search:Enabled</c> - <c>find</c> over tasks and facts and similar pairs; needs <c>Memory:Enabled</c>.</item>
///         <item><c>Scheduling:Enabled</c> - the job registry and scheduler; needs <c>Memory:Enabled</c>. Off, no directory can be flipped.</item>
///     </list>
/// </summary>
public sealed record HubFeatures(bool Memory, bool Graph, bool Search, bool Scheduling)
{
    public static HubFeatures None { get; } = new(false, false, false, false);

    /// <exception cref="InvalidOperationException">
    ///     A switch that is not <c>true</c> or <c>false</c>, or one whose needed switch is off:
    ///     the hub does not start on a config it would misread.
    /// </exception>
    public static HubFeatures From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var features = new HubFeatures(Flag(configuration, "Memory:Enabled"), Flag(configuration, "Graph:Enabled"),
            Flag(configuration, "Search:Enabled"),
            Flag(configuration, "Scheduling:Enabled"));
        if (features.Memory && !features.Graph)
            throw Bad("Memory:Enabled needs Graph:Enabled: the import and every added fact write the graph");
        if (features.Search && !features.Memory)
            throw Bad("Search:Enabled needs Memory:Enabled: it searches facts");
        if (features.Scheduling && !features.Memory)
            throw Bad("Scheduling:Enabled needs Memory:Enabled: its one job checks facts");
        return features;
    }

    /// <summary>
    ///     The features with the switches named (<c>Memory</c>, <c>Graph</c>, <c>Search</c>, <c>Scheduling</c>) on and the
    ///     rest off,
    ///     checked as <see cref="From" /> checks them: the <c>preflight</c> verb's <c>--enable</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">A name that is no switch, or one whose needed switch is off.</exception>
    public static HubFeatures FromSwitches(IEnumerable<string> switches)
    {
        ArgumentNullException.ThrowIfNull(switches);
        string[] known = ["Memory", "Graph", "Search", "Scheduling"];
        var on = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in switches.Select(s => s.Trim()))
        {
            if (!known.Contains(name, StringComparer.OrdinalIgnoreCase))
                throw Bad($"'{name}' is not a switch ({string.Join(", ", known)})");
            on[name + ":Enabled"] = "true";
        }

        return From(new ConfigurationBuilder().AddInMemoryCollection(on).Build());
    }

    private static bool Flag(IConfiguration configuration, string key)
    {
        return configuration[key] is not { Length: > 0 } value ? false
            : bool.TryParse(value, out var on) ? on
            : throw Bad($"{key} '{value}' is not true or false");
    }

    private static InvalidOperationException Bad(string message)
    {
        return new InvalidOperationException($"machine config: {message}");
    }
}

/// <summary>
///     A module's EF context: over the hub's connection (the migration), and over no connection at all (its model
///     alone).
/// </summary>
internal sealed record ModuleContext(Func<SqliteConnection, DbContext> Open, Func<DbContext> Model)
{
    public static ModuleContext Of<TCtx>(Func<DbContextOptions<TCtx>, TCtx> create) where TCtx : DbContext
    {
        return new ModuleContext(c => create(new DbContextOptionsBuilder<TCtx>().UseSqlite(c).Options),
            // the model only: the connection string is never opened
            () => create(new DbContextOptionsBuilder<TCtx>().UseSqlite("Data Source=:memory:").Options));
    }
}

/// <summary>The modules this hub runs: one list, so every migrated module's tables are checked by every backup.</summary>
internal static class HubModules
{
    /// <summary>
    ///     Every module context with migrations, in the order they are applied: UBT, Sessions and Site always, the
    ///     optional ones by their switches.
    /// </summary>
    public static IReadOnlyList<ModuleContext> Contexts(HubFeatures features)
    {
        var contexts = new List<ModuleContext>
        {
            ModuleContext.Of<UbtDbContext>(o => new UbtDbContext(o)),
            ModuleContext.Of<SessionsDbContext>(o => new SessionsDbContext(o)),
            ModuleContext.Of<SiteDbContext>(o => new SiteDbContext(o))
        };
        if (features.Memory)
            contexts.Add(ModuleContext.Of<MemoryDbContext>(o => new MemoryDbContext(o)));
        if (features.Graph)
        {
            contexts.Add(ModuleContext.Of<GraphDbContext>(o => new GraphDbContext(o)));
            // the Atlas's own tables (its generations) live with the graph it is a view of
            contexts.Add(ModuleContext.Of<AtlasDbContext>(o => new AtlasDbContext(o)));
        }

        if (features.Scheduling)
            contexts.Add(ModuleContext.Of<SchedulingDbContext>(o => new SchedulingDbContext(o)));
        return contexts;
    }

    /// <summary>
    ///     What a backup copy is checked against, read from the EF models, never a list kept by hand: every table, and every
    ///     logged table whose rows the change log must explain.
    /// </summary>
    public static BackupTables BackupTables(HubFeatures features)
    {
        var required = new SortedSet<string>(HubBackup.StorageTables(), StringComparer.Ordinal);
        var logged = new Dictionary<string, string>(StringComparer.Ordinal);
        var mapped = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        foreach (var module in Contexts(features))
        {
            using var db = module.Model();
            required.UnionWith(HubBackup.TablesOf(db));
            foreach (var (entity, table) in LogVerifier.LoggedTables(db))
                logged.Add(entity, table);
            foreach (var (table, columns) in LogVerifier.MappedColumns(db))
                AddMapped(mapped, table, columns);
        }

        return new BackupTables([.. required], logged, mapped);
    }

    /// <summary>Records the columns a module maps in <paramref name="table" />; a table two modules map gets both sets.</summary>
    internal static void AddMapped(Dictionary<string, IReadOnlySet<string>> mapped, string table,
        IReadOnlySet<string> columns)
    {
        if (!mapped.TryGetValue(table, out var known))
            mapped[table] = columns;
        else
            mapped[table] = new HashSet<string>(known.Concat(columns), StringComparer.Ordinal);
    }
}

/// <summary>
///     The tables a backup copy must hold, the logged ones, and the columns this build maps in each logged table (for
///     <see cref="LogVerifier" /> after a rollback).
/// </summary>
internal sealed record BackupTables(
    IReadOnlyList<string> Required,
    IReadOnlyDictionary<string, string> Logged,
    IReadOnlyDictionary<string, IReadOnlySet<string>> Mapped);