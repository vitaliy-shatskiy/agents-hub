using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using AgentsHub.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.TestSupport;

public sealed record HubContextSpec(
    Func<SqliteConnection, DbContext> Open,
    Action<HubWriter> Register,
    bool HasMigrations,
    Type? Context = null)
{
    public static HubContextSpec For<TCtx>(Func<DbContextOptions<TCtx>, TCtx> create, bool hasMigrations)
        where TCtx : DbContext
    {
        return new HubContextSpec(c => create(new DbContextOptionsBuilder<TCtx>().UseSqlite(c).Options),
            w => w.Register(create),
            hasMigrations, typeof(TCtx));
    }
}

public sealed record DerivedSpec(
    Func<SqliteConnection, CancellationToken, Task> EnsureAsync,
    Func<SqliteConnection, CancellationToken, Task<IReadOnlyList<string>>> MissingAsync)
{
    public static DerivedSpec None { get; } =
        new((_, _) => Task.CompletedTask, (_, _) => Task.FromResult<IReadOnlyList<string>>([]));
}

public sealed class TempHubDb : IAsyncDisposable
{
    private static readonly string Dir = Path.Combine(Path.GetTempPath(), "aghub-tests");
    private static readonly ConcurrentDictionary<TemplateKey, Lazy<Task<string>>> Templates = new();
    private static readonly ConcurrentQueue<string> TemplateFiles = new();

    private readonly IReadOnlyList<HubContextSpec> _contexts;
    private readonly DerivedSpec _derived;

    static TempHubDb()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            foreach (var path in TemplateFiles)
                DeleteFiles(path);
        };
    }

    private TempHubDb(HubDbOptions options, FakeTimeProvider time, IReadOnlyList<HubContextSpec> contexts,
        DerivedSpec derived)
    {
        Options = options;
        Time = time;
        _contexts = contexts;
        _derived = derived;
        Writer = StartWriter();
        Reader = new HubReader(options);
    }

    public HubDbOptions Options { get; }
    public FakeTimeProvider Time { get; }
    public HubWriter Writer { get; private set; }
    public HubReader Reader { get; }

    public async ValueTask DisposeAsync()
    {
        await Writer.DisposeAsync();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            File.Delete(Options.Path + suffix);
    }

    public static Task<TempHubDb> CreateAsync()
    {
        return CreateAsync([
            HubContextSpec.For<TestEntityContext>(o => new TestEntityContext(o), false)
        ]);
    }

    public static async Task<TempHubDb> CreateAsync(IReadOnlyList<HubContextSpec> contexts,
        FakeTimeProvider? time = null, DerivedSpec? derived = null)
    {
        derived ??= DerivedSpec.None;
        var key = TemplateKey.For(contexts, derived);
        if (key is null)
            return await CreateMigratedAsync(contexts, time, derived);
        var template = await TemplateAsync(key, contexts, derived);
        var options = NewOptions("");
        File.Copy(template, options.Path);
        return new TempHubDb(options, time ?? new FakeTimeProvider(), contexts, derived);
    }

    public static async Task<TempHubDb> CreateMigratedAsync(IReadOnlyList<HubContextSpec> contexts,
        FakeTimeProvider? time = null,
        DerivedSpec? derived = null)
    {
        derived ??= DerivedSpec.None;
        var options = NewOptions("");
        await BuildAsync(options, contexts, derived);
        return new TempHubDb(options, time ?? new FakeTimeProvider(), contexts, derived);
    }

    private static HubDbOptions NewOptions(string prefix)
    {
        Directory.CreateDirectory(Dir);
        return new HubDbOptions { Path = Path.Combine(Dir, $"{prefix}{Guid.NewGuid():N}.db") };
    }

    private static async Task BuildAsync(HubDbOptions options, IReadOnlyList<HubContextSpec> contexts,
        DerivedSpec derived)
    {
        await MigrateAsync(options, contexts, derived);
        await using var conn = HubDb.Open(options, false);
        foreach (var spec in contexts.Where(x => !x.HasMigrations))
        {
            await using var db = spec.Open(conn);
            await db.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
        }
    }

    private static async Task<string> TemplateAsync(TemplateKey key, IReadOnlyList<HubContextSpec> contexts,
        DerivedSpec derived)
    {
        var lazy = Templates.GetOrAdd(key, _ => new Lazy<Task<string>>(() => BuildTemplateAsync(contexts, derived)));
        try
        {
            return await lazy.Value;
        }
        catch
        {
            Templates.TryRemove(new KeyValuePair<TemplateKey, Lazy<Task<string>>>(key, lazy));
            throw;
        }
    }

    private static async Task<string> BuildTemplateAsync(IReadOnlyList<HubContextSpec> contexts, DerivedSpec derived)
    {
        var options = NewOptions($"template-{Environment.ProcessId}-");
        TemplateFiles.Enqueue(options.Path);
        await BuildAsync(options, contexts, derived);
        // fold the WAL into the main file so one file copy carries everything; journal_mode=WAL stays in the file header
        await using (var conn = HubDb.Open(options, false))
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
            await cmd.ExecuteNonQueryAsync();
        }

        var wal = new FileInfo(options.Path + "-wal");
        if (wal.Exists && wal.Length > 0)
            throw new InvalidOperationException($"template WAL {wal.FullName} not empty after the checkpoint");
        // no pooled connection keeps the template open while tests copy it
        HubDb.Release(options);
        return options.Path;
    }

    private static void DeleteFiles(string path)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            try
            {
                File.Delete(path + suffix);
            }
            catch (IOException ex)
            {
                // process exit: a file still held is left in the temp directory, never a reason to fail the run
                Console.Error.WriteLine($"TempHubDb: template {path}{suffix} not deleted: {ex.Message}");
            }
    }

    public async Task RestartAsync()
    {
        await Writer.DisposeAsync();
        await MigrateAsync(Options, _contexts, _derived);
        Writer = StartWriter();
    }

    private static Task MigrateAsync(HubDbOptions options, IReadOnlyList<HubContextSpec> contexts, DerivedSpec derived)
    {
        return HubDb.MigrateAsync(options, contexts.Where(x => x.HasMigrations).Select(x => x.Open),
            derived.EnsureAsync, derived.MissingAsync,
            CancellationToken.None);
    }

    private HubWriter StartWriter()
    {
        var writer = new HubWriter(Options, Time);
        foreach (var spec in _contexts)
            spec.Register(writer);
        return writer;
    }

    public async Task<long> ScalarAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var conn = HubDb.Open(Options, true);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    public async Task<string> AllTextAsync(string table)
    {
        await using var conn = HubDb.Open(Options, true);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT * FROM \"{table}\"";
        await using var r = await cmd.ExecuteReaderAsync();
        var text = new StringBuilder();
        while (await r.ReadAsync())
            for (var i = 0; i < r.FieldCount; i++)
                switch (r.GetValue(i))
                {
                    case string s:
                        text.AppendLine(s);
                        break;
                    case byte[] b:
                        text.AppendLine(Encoding.UTF8.GetString(b)).AppendLine(Convert.ToBase64String(b))
                            .AppendLine(Base64Url.EncodeToString(b));
                        break;
                }

        return text.ToString();
    }

    public void Sql(string sql)
    {
        using var c = HubDb.Open(Options, false);
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public async Task<IReadOnlyList<ChangeRow>> LogAsync()
    {
        await using var conn = HubDb.Open(Options, true);
        return await ChangeLogReader.SinceAsync(conn, null, 0, int.MaxValue, CancellationToken.None);
    }

    public Task<long> InsertTestItemAsync(string name)
    {
        return Writer.WriteAsync(ChangeContext.Owner, async (s, c) =>
        {
            var item = new TestItem { Name = name };
            s.Db<TestEntityContext>().Items.Add(item);
            await s.Db<TestEntityContext>().SaveChangesAsync(c);
            return item.Id;
        }, CancellationToken.None);
    }

    /// <summary>
    ///     The context types with their migration flags, in order, and the derived spec's delegates. A delegate whose target
    ///     holds
    ///     captured state is no key (its behaviour may differ per instance); a non-capturing lambda or a static method group
    ///     compares equal.
    /// </summary>
    private sealed record TemplateKey(string Contexts, Delegate Ensure, Delegate Missing)
    {
        public static TemplateKey? For(IReadOnlyList<HubContextSpec> contexts, DerivedSpec derived)
        {
            if (contexts.Any(x => x.Context is null) || !Stateless(derived.EnsureAsync) ||
                !Stateless(derived.MissingAsync))
                return null;
            return new TemplateKey(
                string.Join(";", contexts.Select(x => $"{x.Context?.AssemblyQualifiedName}|{x.HasMigrations}")),
                derived.EnsureAsync, derived.MissingAsync);
        }

        private static bool Stateless(Delegate d)
        {
            return d.GetInvocationList().All(x => x.Target is null
                                                  || x.Target.GetType().GetFields(BindingFlags.Instance |
                                                      BindingFlags.Public | BindingFlags.NonPublic).Length == 0);
        }
    }
}