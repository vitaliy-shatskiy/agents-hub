using System.Globalization;
using AgentsHub.Core;
using AgentsHub.Core.Queue;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using AgentsHub.Sessions;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The hub core's memory wiring in this process, without the pipe; each test owns its folder and core.</summary>
public abstract class MemoryCoreTestBase : IAsyncDisposable
{
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected string Root { get; } = Directory.CreateTempSubdirectory("aghub-core-").FullName;

    protected ServiceProvider? Provider { get; set; }

    protected string Repo => Path.Combine(Root, "repo");
    protected string MemoryDir => Path.Combine(Root, "memory");
    protected string DbPath => Path.Combine(Root, "data", "hub.db");

    protected Envelope Owner => new() { Agent = "owner", Session = "s-core", Cwd = Repo };

    private protected string WorkRepo => Path.Combine(Root, "work-repo");
    private protected string WorkMemoryDir => Path.Combine(Root, "work-memory");

    public async ValueTask DisposeAsync()
    {
        if (Provider is not null)
            await Provider.DisposeAsync();
        TempDirs.DeleteTree(Root);
        GC.SuppressFinalize(this);
    }

    /// <summary>A fresh migrated database with project DM, its repository and one memory root with one invented card.</summary>
    protected async Task<ServiceProvider> StartAsync(ICallerIdentity? caller = null, string? queueDir = null,
        string? checkRoot = null, string? backupDir = null,
        IReadOnlyDictionary<string, string?>? extra = null, Action<IServiceCollection>? configure = null)
    {
        Directory.CreateDirectory(Repo);
        Directory.CreateDirectory(MemoryDir);
        // the host builds its hosted services, the writer among them, before the migration runs: an install has its data directory already
        Directory.CreateDirectory(Path.GetDirectoryName(DbPath)!);
        await File.WriteAllTextAsync(Path.Combine(MemoryDir, "build-etiquette.md"),
            "---\nname: build-etiquette\ndescription: How builds run on the shared machine\nmetadata:\n  type: feedback\n---\n\n"
            + "Run builds with nice on the shared machine.\n**Why:** others build at the same time.\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(MemoryDir, "MEMORY.md"),
            "# Memory\n\n- [Build etiquette](build-etiquette.md) - builds\n", Ct);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Hub:DataPath"] = DbPath,
            ["Hub:QueueDir"] = queueDir,
            ["Hub:BackupDir"] = backupDir,
            ["Hub:PipeName"] = $"agents-hub-test-{Guid.NewGuid():N}",
            // every memory switch is off unless the machine config turns it on
            ["Memory:Enabled"] = "true",
            ["Graph:Enabled"] = "true",
            ["Search:Enabled"] = "true",
            ["Scheduling:Enabled"] = "true",
            ["Memory:Roots:0:Path"] = MemoryDir,
            ["Memory:Roots:0:Org"] = "Personal",
            ["Memory:Roots:0:ProjectKey"] = "DM",
            ["Memory:Roots:0:RepoPath"] = Repo,
            ["Memory:CheckRoots:0"] = checkRoot ?? Repo
        }).AddInMemoryCollection(extra ?? new Dictionary<string, string?>()).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        Program.AddHubServices(services, config);
        // the in-process calls have no pipe: the transport's answer is the test's (the owner unless a test says otherwise)
        services.AddSingleton(caller ?? new FixedCaller { Owner = true });
        configure?.Invoke(services);
        Provider = services.BuildServiceProvider();
        await Migration(Provider).StartingAsync(Ct);
        await Provider.GetRequiredService<IUbtService>().AddProjectAsync(
            new NewProject("Personal", DataClass.Personal, "DM", "Demo", Repo),
            ChangeContext.Owner, Ct);
        return Provider;
    }

    /// <summary>Not started until the test starts it.</summary>
    private protected static SchedulerService Scheduler(IServiceProvider s)
    {
        return s.GetServices<IHostedService>().OfType<SchedulerService>().Single();
    }

    protected static IHostedLifecycleService Migration(IServiceProvider s)
    {
        return (IHostedLifecycleService)s.GetServices<IHostedService>().Single(h => h.GetType().Name == "HubMigration");
    }

    protected static MemoryGrpcService Memory(IServiceProvider s)
    {
        return s.GetRequiredService<MemoryGrpcService>();
    }

    protected static ServerCallContext Call(string method = "test")
    {
        return new ReplayCallContext(method, Ct);
    }

    /// <summary>Through the core's interceptor: module exceptions arrive as status codes.</summary>
    protected static Task<TReply> Mapped<TRequest, TReply>(TRequest request,
        Func<TRequest, ServerCallContext, Task<TReply>> handler)
        where TRequest : class where TReply : class
    {
        return new ErrorMapping(NullLogger<ErrorMapping>.Instance).UnaryServerHandler(request, Call(),
            (r, c) => handler(r, c));
    }

    protected async Task<long> ScalarAsync(string sql)
    {
        await using var conn = HubDb.Open(new HubDbOptions { Path = DbPath }, true);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(Ct), CultureInfo.InvariantCulture);
    }

    private protected static Envelope AgentAt(string cwd)
    {
        return new Envelope { Agent = "codex", Session = "s-agent", Cwd = cwd };
    }

    /// <summary>Adds a work root (project WK at <see cref="WorkRepo" />) and imports both roots.</summary>
    private protected async Task<ServiceProvider> StartWithAWorkCardAsync()
    {
        Directory.CreateDirectory(WorkRepo);
        Directory.CreateDirectory(WorkMemoryDir);
        await File.WriteAllTextAsync(Path.Combine(WorkMemoryDir, "client-rollout.md"),
            "---\nname: client-rollout\ndescription: How the client rollout runs\nmetadata:\n  type: project\n---\n\n"
            + "The rollout goes region by region.\n", Ct);
        var s = await StartAsync(extra: new Dictionary<string, string?>
        {
            ["Memory:Roots:1:Path"] = WorkMemoryDir,
            ["Memory:Roots:1:Org"] = "Acme",
            ["Memory:Roots:1:ProjectKey"] = "WK",
            ["Memory:Roots:1:RepoPath"] = WorkRepo
        });
        await s.GetRequiredService<IUbtService>()
            .AddProjectAsync(new NewProject("Acme", DataClass.Work, "WK", "Work project", WorkRepo),
                ChangeContext.Owner, Ct);
        await Memory(s).MemoryImport(new MemoryImportRequest { Envelope = Owner }, Call());
        await FlipEveryDirectoryAsync(s);
        return s;
    }

    /// <summary>In a shadow directory the files are the truth: no fact can be added to a card through the hub.</summary>
    private protected static Task FlipEveryDirectoryAsync(IServiceProvider s)
    {
        return s.GetRequiredService<HubWriter>().WriteAsync(ChangeContext.Hub, async (scope, c) =>
        {
            var db = scope.Db<MemoryDbContext>();
            foreach (var directory in await db.Directories.ToListAsync(c))
                directory.State = DirectoryState.Flipped;
            return await db.SaveChangesAsync(c);
        }, Ct);
    }

    private protected async Task<string> CardOrgAsync(string slug)
    {
        var orgId = await Provider!.GetRequiredService<HubReader>()
            .ReadAsync<MemoryDbContext, long>(
                (db, c) => db.Cards.Where(x => x.Slug == slug).Select(x => x.OrgId).SingleAsync(c), Ct);
        return (await Provider!.GetRequiredService<IUbtService>().OrgsAsync(Ct)).Single(o => o.Id == orgId).Name;
    }

    private protected Task<FactInfo> ShowAsync(IServiceProvider s, string fact)
    {
        return Memory(s).FactShow(new FactShowRequest { Envelope = Owner, Fact = fact }, Call())
            .ContinueWith(t => t.Result.Fact, TaskScheduler.Default);
    }

    /// <summary>No switch set; the memory section it holds would stop a hub that runs the memory.</summary>
    private protected async Task<ServiceProvider> StartWithDefaultsAsync(string? queueDir = null)
    {
        Directory.CreateDirectory(Repo);
        Directory.CreateDirectory(Path.GetDirectoryName(DbPath)!);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Hub:DataPath"] = DbPath,
            ["Hub:QueueDir"] = queueDir,
            ["Hub:PipeName"] = $"agents-hub-test-{Guid.NewGuid():N}",
            ["Memory:Roots:0:Path"] = "relative/memory"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        Program.AddHubServices(services, config);
        Provider = services.BuildServiceProvider();
        await Migration(Provider).StartingAsync(Ct);
        return Provider;
    }

    private protected static HubGrpcService Hub(IServiceProvider s)
    {
        return new HubGrpcService(s.GetRequiredService<IUbtService>(), s.GetRequiredService<ISessionService>(),
            s.GetRequiredService<QueueReplayer>());
    }
}
