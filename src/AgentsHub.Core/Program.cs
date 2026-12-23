using System.Security.Principal;
using AgentsHub.Contracts;
using AgentsHub.Contracts.Security;
using AgentsHub.Core.Embedding;
using AgentsHub.Core.Graphql;
using AgentsHub.Core.Queue;
using AgentsHub.Memory;
using AgentsHub.Scheduling;
using AgentsHub.Sessions;
using AgentsHub.Sessions.HookPerf;
using AgentsHub.Site;
using AgentsHub.Storage;
using AgentsHub.Ubt;

namespace AgentsHub.Core;

public static partial class Program
{
    /// <summary>Config <c>Hub:PipeName</c> when unset.</summary>
    public const string DefaultPipeName = "agents-hub";

    /// <summary>Config <c>Hub:DataPath</c> when unset; environment variables are expanded.</summary>
    public const string DefaultDataPath = @"%ProgramData%\AgentsHub\data\hub.db";

    /// <summary>The Error a hub logs once when its site port is taken; <c>aghub backup</c> prints the same problem.</summary>
    internal const string SitePortBusyMessage =
        "the site is off: port {Port} on 127.0.0.1 is taken - in use by another program (netstat -ano | findstr :{Port}) or in a range Windows reserves (netsh interface ipv4 show excludedportrange protocol=tcp); the hub serves the agents' pipe. Free the port or set Hub:SitePort to another, then restart the hub";

    /// <summary>
    ///     The hub (<see cref="Build" />), or with the verb <c>preflight</c> the check of a database copy (
    ///     <see cref="Preflight" />),
    ///     which builds no host.
    /// </summary>
    public static async Task<int> Main(string[] args)
    {
        if (args is ["schema", "export", "--output", var output])
        {
            await HubSchema.ExportAsync(output, CancellationToken.None).ConfigureAwait(false);
            return 0;
        }

        if (args is ["preflight", ..])
        {
            var (exit, errors) = await Preflight.RunAsync(args[1..], CancellationToken.None).ConfigureAwait(false);
            if (exit == 0)
                await StdIo.Out.WriteLineAsync(Preflight.Verified).ConfigureAwait(false);
            foreach (var line in errors)
                await StdIo.Error.WriteLineAsync(line).ConfigureAwait(false);
            return exit;
        }

        await Build(args).RunAsync().ConfigureAwait(false);
        return 0;
    }

    /// <summary>
    ///     The hub host: gRPC over the named pipe, over the database <c>Hub:DataPath</c>, replaying the offline queue
    ///     (<c>Hub:QueueDir</c>) and keeping backups (<c>Hub:BackupDir</c>, every <c>Hub:BackupEveryHours</c>). The database
    ///     is migrated before the pipe opens. With <c>Hub:Swap</c> the start is swap-private (<see cref="SwapId" />).
    /// </summary>
    /// <param name="configure">Test only: more services, registered after the hub's own.</param>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        { Args = args, ContentRootPath = AppContext.BaseDirectory });
        builder.AddHubHosting();
        var site = SiteOptions.From(builder.Configuration);
        builder.AddSiteHosting(site);
        AddHubServices(builder.Services, builder.Configuration);
        builder.Services.AddGrpc(o =>
        {
            o.Interceptors.Add<ErrorMapping>();
            o.Interceptors.Add<SessionActivityRecorder>();
        });
        configure?.Invoke(builder);

        var app = builder.Build();
        app.UseSiteHeaders(site);
        app.UseSiteFiles(site);
        app.UseRouting();
        app.UseTransportGate();
        app.UseSiteAuthentication(site);
        // every endpoint carries PipeOnly or TcpOnly (D110)
        app.MapGrpcService<HubGrpcService>().WithMetadata(new PipeOnly());
        app.MapGrpcService<MemoryGrpcService>().WithMetadata(new PipeOnly());
        app.MapGrpcService<GitGrpcService>().WithMetadata(new PipeOnly());
        app.MapSite(site);
        if (SwapId(app.Configuration) is { } swap)
            LogSwapPrivate(app.Logger, swap);
        if (site.BusyPort is { } busy)
            LogSitePortBusy(app.Logger, busy);
        if (site.Ipv6Taken)
            LogSiteIpv6Taken(app.Logger, site.Port);
        if (site.ConfigProblem is { } problem)
            LogSiteConfig(app.Logger, problem);
        return app;
    }

    /// <summary>
    ///     <c>Hub:Swap</c>: the swap whose installer started this process; none = a normal start. A swap-private start
    ///     migrates, serves only <see cref="SwapPipe.Name" /> and starts no writer of its own.
    /// </summary>
    /// <exception cref="InvalidOperationException">The value is not a swap id.</exception>
    internal static string? SwapId(IConfiguration configuration)
    {
        return configuration["Hub:Swap"] switch
        {
            null or "" => null,
            { Length: 32 } id when id.All(char.IsAsciiHexDigitLower) => id,
            var id => throw new InvalidOperationException(
                $"Hub:Swap is not a swap id (32 lowercase hex digits): '{id}'")
        };
    }

    internal static string DataPath(IConfiguration configuration)
    {
        return Path.GetFullPath(
            Environment.ExpandEnvironmentVariables(configuration["Hub:DataPath"] is { Length: > 0 } p
                ? p
                : DefaultDataPath));
    }

    /// <summary>The pipe this process serves: <c>Hub:PipeName</c>, or its swap pipe in a swap-private start.</summary>
    /// <exception cref="InvalidOperationException"><c>Hub:Swap</c> is not a swap id.</exception>
    internal static string ServedPipe(IConfiguration configuration)
    {
        var pipe = configuration["Hub:PipeName"] is { Length: > 0 } name ? name : DefaultPipeName;
        return SwapId(configuration) is { } swap ? SwapPipe.Name(pipe, swap) : pipe;
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message =
            "swap-private start {SwapId}: agents cannot reach this hub until aghub install commits or repairs the swap; if no aghub install --apply runs, run it in an elevated terminal")]
    static partial void LogSwapPrivate(ILogger log, string swapId);

    [LoggerMessage(Level = LogLevel.Error, Message = SitePortBusyMessage)]
    static partial void LogSitePortBusy(ILogger log, int port);

    [LoggerMessage(Level = LogLevel.Warning,
        Message =
            "something listens on [::1]:{Port}: a browser's localhost may reach it before the site on 127.0.0.1:{Port}")]
    static partial void LogSiteIpv6Taken(ILogger log, int port);

    [LoggerMessage(Level = LogLevel.Error, Message = "{Problem}")]
    static partial void LogSiteConfig(ILogger log, string problem);

    /// <summary>
    ///     Everything <see cref="Build" /> registers besides hosting and gRPC; a test host builds it over a temp database
    ///     without the pipe, which needs Windows.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    ///     The machine config cannot be read (<see cref="HubFeatures.From" />,
    ///     <see cref="MemoryConfig.From" />).
    /// </exception>
    private static (QueueOptions Queue, BackupOptions Backup) QueueAndBackup(IConfigurationSection hub, string? swap)
    {
        // a swap-private start replays nothing: queued writes wait for the committed build
        var queue = new QueueOptions(swap is null && hub["QueueDir"] is { Length: > 0 } q
            ? Path.GetFullPath(Environment.ExpandEnvironmentVariables(q))
            : null);
        var every = hub.GetValue("BackupEveryHours", BackupOptions.DefaultEveryHours);
        var backup = new BackupOptions(
            hub["BackupDir"] is { Length: > 0 } b ? Path.GetFullPath(Environment.ExpandEnvironmentVariables(b)) : null,
            TimeSpan.FromHours(every > 0 ? every : BackupOptions.DefaultEveryHours));
        return (queue, backup);
    }

    /// <summary>The weekly hook-perf job: <c>HookPerf:Journal</c> (none = no data), <c>HookPerf:Project</c> (none = no task).</summary>
    private static HookPerfJob HookPerf(IServiceProvider s, IConfigurationSection perf, HubDbOptions db)
    {
        var journal = perf["Journal"] is { Length: > 0 } path ? path : null;
        var project = perf["Project"] is { Length: > 0 } key ? key : null;
        return new HookPerfJob(s.GetRequiredService<IUbtService>(), journal, project,
            Path.GetDirectoryName(db.Path)!, s.GetRequiredService<TimeProvider>());
    }

    internal static void AddHubServices(IServiceCollection services, IConfiguration configuration)
    {
        var hub = configuration.GetSection("Hub");
        var swap = SwapId(configuration);
        var db = new HubDbOptions { Path = DataPath(configuration) };
        var (queue, backup) = QueueAndBackup(hub, swap);
        var features = HubFeatures.From(configuration);
        // the memory section is read only by a hub that runs memory: others never stop on it
        var memory = features.Memory ? MemoryConfig.From(configuration) : MemoryConfig.None;

        services.AddSingleton(db);
        services.AddSingleton(features);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(s =>
        {
            // the writer opens the database file before any hosted service starts
            HubMigration.CreateDataDirectory(db);
            return new HubWriter(db, s.GetRequiredService<TimeProvider>(), s.GetRequiredService<ILogger<HubWriter>>());
        });
        services.AddSingleton(s => new HubReader(db, s.GetRequiredService<ILogger<HubReader>>()));
        services.AddSingleton<IUbtService>(s =>
            new UbtService(s.GetRequiredService<HubWriter>(), s.GetRequiredService<HubReader>(),
                s.GetRequiredService<TimeProvider>()));
        // off by default; registered first: the search takes the model when there is one
        services.AddHubEmbedding(EmbeddingConfig.From(configuration, features, Path.GetDirectoryName(db.Path)!),
            features.Scheduling,
            swap is null);
        services.AddHubMemory(memory, features);
        // D95 freshness: the Indexer, the index job and the file watchers (with memory on)
        var atlas = AtlasConfig.From(configuration);
        services.AddSingleton(atlas); // the owner's Atlas push asks whether this hub reads the Atlas itself
        services.AddSingleton(s => new AgentUsageExporter(AgentUsageOptions.From(configuration),
            s.GetRequiredService<TimeProvider>(), s.GetService<ILogger<AgentUsageExporter>>()));
        services.AddHubFreshness(memory, features, atlas, swap is null);
        // with memory on, the capsule's changed section shows fact changes
        // the hook calls this process saw: the activity the claim-release job reads beside the change log
        services.AddSingleton(s => new SessionActivity(s.GetRequiredService<TimeProvider>()));
        services.AddSingleton<ISessionService>(s =>
        {
            var (facts, ubt) = (s.GetService<IMemoryService>(), s.GetRequiredService<IUbtService>());
            var roots = s.GetRequiredService<MemoryConfig>();
            return new SessionService(s.GetRequiredService<HubWriter>(), s.GetRequiredService<HubReader>(), ubt,
                s.GetRequiredService<TimeProvider>(), facts, s.GetRequiredService<SessionActivity>(),
                // a stale reason in the capsule passes the site's scope rule
                facts is not null && SiteScopes.Applies(facts, s.GetService<HubFeatures>())
                    ? (projectId, ct) => SiteScopes.ProjectReasonsAsync(projectId, facts, ubt, roots, ct)
                    : null);
        });
        // the site's user, passkeys and enrolment tokens (D106); its context migrates whatever the switches say
        services.AddSingleton<ISiteService>(s => new SiteService(s.GetRequiredService<HubWriter>(),
            s.GetRequiredService<HubReader>(), s.GetRequiredService<TimeProvider>()));
        services.AddSingleton<ICallerIdentity>(_ =>
            new PipeCallerIdentity(OperatingSystem.IsWindows() && hub["OwnerSid"] is { Length: > 0 } sid
                ? new SecurityIdentifier(sid)
                : null));
        // step-up grants are the core's, so a core built without the site resolves the owner rule
        services.AddSingleton<IStepUpGrants, StepUpGrants>();
        services.AddSingleton(s =>
            new OwnerRule(s.GetRequiredService<ICallerIdentity>(), s.GetRequiredService<IStepUpGrants>()));
        services.AddSingleton(queue);
        services.AddSingleton<QueueReplayer>();
        services.AddHostedService<HubMigration>();
        services.AddHostedService<QueueReplayService>();
        // runs in the starting phase, after the migration and before the queue replay (which starts once the host has started);
        // a swap-private start writes nothing: the committed build gives the slots
        if (swap is null)
            services.AddHostedService<ColourSlotStart>();
        // the graph's mirror of UBT task links (D153); a swap-private start writes nothing
        if (features.Graph && swap is null)
            services.AddHostedService(s => s.GetRequiredService<TaskLinkMirrorService>());
        services.AddSingleton(new HubPipe(ServedPipe(configuration)));
        services.AddHostedService<HubWarmup>();
        services.AddSingleton(s => new BackupService(backup, db, s.GetRequiredService<TimeProvider>(),
            s.GetRequiredService<ILogger<BackupService>>(), features));
        services.AddHostedService(s => s.GetRequiredService<BackupService>());
        // restore test of the newest copy (D14): weekly with the scheduler and at a start when none passed for a week
        services.AddSingleton(s => new RestoreTest(backup,
            Path.Combine(Path.GetDirectoryName(db.Path)!, "restore-test"), features,
            s.GetRequiredService<TimeProvider>(), s.GetRequiredService<ILogger<RestoreTest>>()));
        if (backup.Dir is not null && swap is null)
            services.AddHostedService(s =>
                new RestoreTestStart(s.GetRequiredService<RestoreTest>(), s.GetRequiredService<TimeProvider>()));
        if (features.Scheduling)
        {
            services.AddSingleton<IJobRunner>(s => new RestoreTestJob(s.GetRequiredService<RestoreTest>()));
            // releases the claims of a session whose end never reached the hub
            services.AddSingleton<IJobRunner>(s => new ClaimReleaseJob(s.GetRequiredService<ISessionService>()));
            // the weekly hook speed report over the live hook journal (HookPerf:Journal; none = no data)
            services.AddSingleton<IJobRunner>(s => HookPerf(s, configuration.GetSection("HookPerf"), db));
        }

        // the scheduler last: after migration and queue replay, only with its switch on and never swap-private
        if (features.Scheduling && swap is null)
            services.AddHostedService(s => new SchedulerService(s.GetRequiredService<HubJobs>(),
                SchedulerService.Seeds(features, memory),
                s.GetRequiredService<ILogger<SchedulerService>>()));
    }
}
