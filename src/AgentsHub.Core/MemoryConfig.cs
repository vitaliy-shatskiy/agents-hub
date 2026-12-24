using System.Globalization;
using System.Security;
using AgentsHub.Atlas;
using AgentsHub.Core.Embedding;
using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.TextRefs;
using AgentsHub.Memory;
using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Freshness;
using AgentsHub.Memory.Import;
using AgentsHub.Memory.Push;
using AgentsHub.Scheduling;
using AgentsHub.Search;
using AgentsHub.Search.Embeddings;
using AgentsHub.Site;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AgentsHub.Core;

/// <summary>
///     The memory configuration (D55; nothing machine-specific in code), read once at start:
///     <list type="bullet">
///         <item><c>Memory:Roots:&lt;i&gt;:Path|Org|ProjectKey|RepoPath|ArchiveMarkers:&lt;j&gt;</c> - the imported memory directories;</item>
///         <item><c>Memory:WorkTerms:&lt;term&gt;</c> = organisation name;</item>
///         <item><c>Memory:CheckRoots:&lt;i&gt;</c> - where a registered check may look; none = every root's path and repository;</item>
///         <item>
///             <c>Memory:SimilarThreshold</c>, <c>Memory:Find:VectorFloor|RecentDays|NoAnswerFloor</c>,
///             <c>Memory:Push:MeaningThreshold</c>, <c>Memory:AgingDays</c>, <c>Memory:AgingSpreadDays</c>,
///             <c>Memory:Cascade:Depth|Cap</c>;
///         </item>
///         <item><c>Graph:GitPath</c> - the full path of git, never looked up on PATH; none: a <c>git-ref-exists</c> check answers "unknown".</item>
///     </list>
///     Environment variables in paths are expanded; every path must then be fully qualified.
/// </summary>
public sealed record MemoryConfig(
    IReadOnlyList<MemoryRoot> Roots,
    IReadOnlyDictionary<string, string> WorkTerms,
    IReadOnlyList<string> CheckRoots,
    double SimilarThreshold,
    HybridSearchOptions Find,
    string? GitPath = null)
{
    /// <summary>
    ///     <c>Memory:RescanMinutes</c> (1-59): the period of the <c>memory-rescan</c> job; a directory is flipped only while it
    ///     runs.
    /// </summary>
    public int RescanMinutes { get; init; } = 15;

    /// <summary>
    ///     <c>Memory:CheckOverdueMinutes</c> (60-1440): a registered check that has not held this long makes its fact "needs
    ///     check" (D143).
    /// </summary>
    public int CheckOverdueMinutes { get; init; } = 120;

    /// <summary><c>Memory:Push:MeaningThreshold</c> (cosine in (0, 1]): the prompt's nearest fact is pushed at or above it.</summary>
    public double PushMeaningThreshold { get; init; } = FactPushService.DefaultMeaningThreshold;

    /// <summary><c>Memory:AgingDays</c> (1-3650): an uncited fact with no check, unused this long, is shown with <c>check:</c>.</summary>
    public int AgingDays { get; init; } = FactAging.DefaultUnusedDays;

    /// <summary>
    ///     <c>Memory:AgingSpreadDays</c> (0-90): spreads each fact's ageing (<see cref="FactAging.Spread" />) so they do not all
    ///     show <c>check:</c> on one day. An expiry is never spread.
    /// </summary>
    public int AgingSpreadDays { get; init; } = FactAging.DefaultSpreadDays;

    /// <summary><c>Memory:Cascade:Depth</c> (0-3, 0 = off): levels of facts naming a superseded or retired fact that get marked.</summary>
    public int CascadeDepth { get; init; } = FactCascade.DefaultDepth;

    /// <summary><c>Memory:Cascade:Cap</c> (1-500): the most facts one write marks; the rest are logged.</summary>
    public int CascadeCap { get; init; } = FactCascade.DefaultCap;

    /// <summary>
    ///     <c>Tasks:SimilarThreshold</c> (cosine in (0, 1]): an agent's task add this close to a live task of the project, with
    ///     no rare token telling them apart, is refused (<see cref="TaskNearDuplicates" />).
    /// </summary>
    public double TaskSimilarThreshold { get; init; } = TaskNearDuplicates.DefaultThreshold;

    public static MemoryConfig None { get; } = new([], new Dictionary<string, string>(), [],
        SimilarFacts.DefaultThreshold, new HybridSearchOptions());

    /// <exception cref="InvalidOperationException">
    ///     A root without a path or an organisation, a path that is not fully qualified, or a
    ///     number that does not parse: the hub does not start on a config it would misread.
    /// </exception>
    public static MemoryConfig From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var memory = configuration.GetSection("Memory");
        var roots = new List<MemoryRoot>();
        foreach (var r in memory.GetSection("Roots").GetChildren())
        {
            var path = FullPath(r["Path"], $"Memory:Roots:{r.Key}:Path");
            var org = r["Org"] is { Length: > 0 } o ? o : throw Bad($"Memory:Roots:{r.Key}:Org is required");
            var markers = r.GetSection("ArchiveMarkers").GetChildren().Select(m => m.Value).OfType<string>()
                .Where(m => m.Length > 0).ToList();
            roots.Add(new MemoryRoot(path, org, r["ProjectKey"] is { Length: > 0 } key ? key : null,
                markers.Count > 0 ? markers : null,
                r["RepoPath"] is { Length: > 0 } repo ? FullPath(repo, $"Memory:Roots:{r.Key}:RepoPath") : null));
        }

        var terms = memory.GetSection("WorkTerms").GetChildren().Where(t => t.Value is { Length: > 0 })
            .ToDictionary(t => t.Key, t => t.Value!, StringComparer.Ordinal);
        var checkRoots = memory.GetSection("CheckRoots").GetChildren()
            .Select(c => FullPath(c.Value, $"Memory:CheckRoots:{c.Key}")).ToList();
        if (checkRoots.Count == 0)
            checkRoots =
            [
                .. roots.SelectMany(r => r.RepoPath is null ? [r.Path] : new[] { r.Path, r.RepoPath })
                    .Distinct(StringComparer.Ordinal)
            ];
        var find = new HybridSearchOptions(Number(memory["Find:VectorFloor"], "Memory:Find:VectorFloor", 0.3),
            (int)Number(memory["Find:RecentDays"], "Memory:Find:RecentDays", 30),
            Number(memory["Find:NoAnswerFloor"], "Memory:Find:NoAnswerFloor", 0.35));
        try
        {
            find.Validate();
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw Bad($"Memory:Find: {ex.Message}");
        }

        var threshold = Number(memory["SimilarThreshold"], "Memory:SimilarThreshold", SimilarFacts.DefaultThreshold);
        if (threshold is <= 0 or > 1)
            throw Bad("Memory:SimilarThreshold is a cosine in (0, 1]");
        var git = configuration["Graph:GitPath"] is { Length: > 0 } g
            ? Environment.ExpandEnvironmentVariables(g)
            : null;
        var rescan = Number(memory["RescanMinutes"], "Memory:RescanMinutes", 15);
        if (rescan is < 1 or > 59 || rescan != Math.Floor(rescan))
            throw Bad("Memory:RescanMinutes is a whole number of minutes from 1 to 59");
        var overdue = Number(memory["CheckOverdueMinutes"], "Memory:CheckOverdueMinutes", 120);
        if (overdue is < 60 or > 1440 || overdue != Math.Floor(overdue))
            throw Bad("Memory:CheckOverdueMinutes is a whole number of minutes from 60 to 1440");
        var meaning = Number(memory["Push:MeaningThreshold"], "Memory:Push:MeaningThreshold",
            FactPushService.DefaultMeaningThreshold);
        if (meaning is <= 0 or > 1)
            throw Bad("Memory:Push:MeaningThreshold is a cosine in (0, 1]");
        var aging = Number(memory["AgingDays"], "Memory:AgingDays", FactAging.DefaultUnusedDays);
        if (aging is < 1 or > 3650 || aging != Math.Floor(aging))
            throw Bad("Memory:AgingDays is a whole number of days from 1 to 3650");
        var spread = Number(memory["AgingSpreadDays"], "Memory:AgingSpreadDays", FactAging.DefaultSpreadDays);
        if (spread is < 0 or > FactAging.MaxSpreadDays || spread != Math.Floor(spread))
            throw Bad($"Memory:AgingSpreadDays is a whole number of days from 0 to {FactAging.MaxSpreadDays}");
        var depth = Number(memory["Cascade:Depth"], "Memory:Cascade:Depth", FactCascade.DefaultDepth);
        if (depth is < 0 or > FactCascade.MaxDepth || depth != Math.Floor(depth))
            throw Bad($"Memory:Cascade:Depth is a whole number from 0 to {FactCascade.MaxDepth}");
        var cap = Number(memory["Cascade:Cap"], "Memory:Cascade:Cap", FactCascade.DefaultCap);
        if (cap is < 1 or > FactCascade.MaxCap || cap != Math.Floor(cap))
            throw Bad($"Memory:Cascade:Cap is a whole number from 1 to {FactCascade.MaxCap}");
        var tasks = Number(configuration["Tasks:SimilarThreshold"], "Tasks:SimilarThreshold",
            TaskNearDuplicates.DefaultThreshold);
        if (tasks is <= 0 or > 1)
            throw Bad("Tasks:SimilarThreshold is a cosine in (0, 1]");
        return new MemoryConfig(roots, terms, checkRoots, threshold, find, git)
        {
            RescanMinutes = (int)rescan, CheckOverdueMinutes = (int)overdue, PushMeaningThreshold = meaning,
            AgingDays = (int)aging,
            AgingSpreadDays = (int)spread, CascadeDepth = (int)depth, CascadeCap = (int)cap,
            TaskSimilarThreshold = tasks
        };
    }

    private static string FullPath(string? value, string key)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw Bad($"{key} is required");
        var path = Environment.ExpandEnvironmentVariables(value);
        if (!Path.IsPathFullyQualified(path))
            throw Bad($"{key} '{value}' is not a full path");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static double Number(string? value, string key, double fallback)
    {
        return string.IsNullOrWhiteSpace(value)
            ? fallback
            : double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n)
                ? n
                : throw Bad($"{key} '{value}' is not a number");
    }

    private static InvalidOperationException Bad(string message)
    {
        return new InvalidOperationException($"machine config: {message}");
    }
}

/// <summary>
///     The Memory, Graph, Search and Scheduling services, each behind its switch (<see cref="HubFeatures" />).
///     <c>HubMemory</c> is always registered and answers "not enabled" for what is off. Without the embedding model find
///     and the similar report say <c>vectors_used = false</c>.
/// </summary>
public static class MemoryRegistrations
{
    /// <summary>The text-reference parsers whose edges are a fact's citations (D95).</summary>
    public static IReadOnlyList<IGraphParser> CitationParsers()
    {
        return [new TaskIdParser(), new PathParser(), new CommitParser(), new CardLinkParser()];
    }

    /// <summary>
    ///     git's scratch folder (<see cref="GitOptions.ScratchRoot" />): <c>git-scratch</c> in the hub's data folder, the
    ///     folder of
    ///     <c>Hub:DataPath</c>.
    /// </summary>
    private static string GitScratch(HubDbOptions db)
    {
        return Path.Combine(
            Path.GetDirectoryName(db.Path) ??
            throw new InvalidOperationException($"the hub's data path {db.Path} has no folder"), "git-scratch");
    }

    public static IServiceCollection AddHubMemory(this IServiceCollection services, MemoryConfig config,
        HubFeatures features)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(features);
        services.AddSingleton(config);
        if (features.Graph)
        {
            services.AddSingleton<IGraphService>(s => new GraphService(s.GetRequiredService<HubWriter>(),
                s.GetRequiredService<HubReader>(),
                s.GetRequiredService<IUbtService>()));
            // UBT task links in the graph (D153); started by the host on a start that writes
            services.AddSingleton(s => new TaskLinkMirror(s.GetRequiredService<IGraphService>(),
                s.GetRequiredService<IUbtService>(),
                s.GetRequiredService<ILogger<TaskLinkMirror>>()));
            services.AddSingleton(s => new TaskLinkMirrorService(s.GetRequiredService<HubWriter>(),
                s.GetRequiredService<HubReader>(),
                s.GetRequiredService<TaskLinkMirror>(), s.GetRequiredService<TimeProvider>(),
                s.GetRequiredService<ILogger<TaskLinkMirrorService>>()));
        }

        services.AddHubAtlas(features);
        if (features.Memory)
        {
            services.AddSingleton<IWorkTermMatcher>(new WorkTermMatcher(config.WorkTerms));
            // git by its configured full path only (GitOptions); without one the probe answers "unknown". Scratch stays in the hub's
            // data folder
            services.AddSingleton(s =>
                new GitOptions(config.GitPath, GitScratch(s.GetRequiredService<HubDbOptions>())));
            // one git runner for the hub: one container registration, one scratch grant and one self-check, at its first run
            services.AddSingleton(s =>
                new GitProcess(s.GetRequiredService<GitOptions>(), log: s.GetService<ILogger<GitProcess>>()));
            services.AddSingleton(s => new GitCommitProbe(s.GetRequiredService<GitProcess>()));
            // a cited file's history (D145): the same git, reading only inside the configured repositories
            services.AddSingleton<ISourceHistory>(s => new SourceHistory(s.GetRequiredService<GitProcess>()));
            // the commit overlay's listing (D183): the same git and repository checks
            services.AddSingleton<ICommitHistory>(s => new SourceHistory(s.GetRequiredService<GitProcess>()));
            services.AddSingleton<ICheckRegistry>(s =>
                new LazyCheckRegistry(() =>
                    new CheckRegistry(config.CheckRoots, s.GetRequiredService<GitCommitProbe>())));
            // the check a new or imported fact gets when none is named, probed under the hub's account
            services.AddSingleton(s => new DefaultChecks(s.GetRequiredService<ICheckRegistry>(), config.Roots));
            // what a superseded or retired fact marks: one for the hub's writes and the import's
            services.AddSingleton(s =>
                new FactCascade(config.CascadeDepth, config.CascadeCap, s.GetService<ILogger<FactCascade>>()));
            services.AddSingleton<IMemoryService>(s => new MemoryService(s.GetRequiredService<HubWriter>(),
                s.GetRequiredService<HubReader>(),
                s.GetRequiredService<IUbtService>(), s.GetRequiredService<IWorkTermMatcher>(),
                s.GetRequiredService<ICheckRegistry>(),
                s.GetRequiredService<TimeProvider>(), TimeSpan.FromMinutes(config.CheckOverdueMinutes),
                s.GetRequiredService<DefaultChecks>(),
                s.GetRequiredService<IGraphService>(), TimeSpan.FromDays(config.AgingDays), config.AgingSpreadDays,
                s.GetRequiredService<FactCascade>()));
            services.AddSingleton<IMemoryImporter>(s => new MemoryImporter(s.GetRequiredService<HubWriter>(),
                s.GetRequiredService<HubReader>(),
                s.GetRequiredService<IUbtService>(), s.GetRequiredService<IGraphService>(),
                s.GetRequiredService<IWorkTermMatcher>(), CitationParsers(),
                defaults: s.GetRequiredService<DefaultChecks>(), cascade: s.GetRequiredService<FactCascade>()));
            services.AddSingleton<IFactEmbeddingStore>(s =>
                new FactEmbeddingStore(s.GetRequiredService<HubWriter>(), s.GetRequiredService<HubReader>()));
            services.AddSingleton<IFactPush>(s => new FactPushService(s.GetRequiredService<HubWriter>(),
                s.GetRequiredService<HubReader>(),
                s.GetRequiredService<IMemoryService>(), s.GetRequiredService<IGraphService>(),
                s.GetRequiredService<IUbtService>(),
                meaning: s.GetService<IFactMeaning>(), meaningThreshold: config.PushMeaningThreshold,
                log: s.GetService<ILogger<FactPushService>>()));
            // `fact show` records its usage after the reply, through this queue
            services.AddSingleton(s => new FactUsageRecorder(s.GetRequiredService<IFactPush>(),
                s.GetRequiredService<ILogger<FactUsageRecorder>>()));
            services.AddHostedService(s => s.GetRequiredService<FactUsageRecorder>());
            services.AddSingleton<IFactChecks>(s => new CheckService(s.GetRequiredService<IMemoryService>(),
                s.GetRequiredService<ICheckRegistry>(),
                s.GetRequiredService<TimeProvider>()));
            // the generator writes card files of flipped directories only, fed by the hook ping, the memory watcher and the
            // memory-rescan job; no directory is flipped unless that job runs
            services.AddSingleton(s => new Generator(s.GetRequiredService<HubWriter>(),
                s.GetRequiredService<HubReader>(), s.GetRequiredService<IUbtService>()));
            services.AddSingleton<IRescanSchedule>(s => new ScheduledRescan(s.GetService<IHubJobs>(),
                TimeSpan.FromMinutes(config.RescanMinutes),
                s.GetRequiredService<TimeProvider>()));
            services.AddSingleton<IMemoryDirectories>(s => new MemoryDirectories(s.GetRequiredService<HubWriter>(),
                s.GetRequiredService<HubReader>(),
                s.GetRequiredService<IMemoryImporter>(), s.GetRequiredService<Generator>(), config.Roots,
                s.GetRequiredService<IRescanSchedule>()));
            services.AddSingleton<IBackFlow>(s => new BackFlowService(s.GetRequiredService<HubReader>(),
                s.GetRequiredService<IMemoryImporter>(),
                s.GetRequiredService<Generator>(), config.Roots, s.GetRequiredService<TimeProvider>()));
            // the cards of the site's tree and one card's file with its rendering
            services.AddSingleton<IMemoryCards>(s => new MemoryCards(s.GetRequiredService<HubReader>(),
                s.GetRequiredService<IUbtService>(),
                s.GetRequiredService<IMemoryService>()));
        }

        if (features.Search)
        {
            services.AddSingleton<IRankFusion, RankFusion>();
            services.AddSingleton(s => new HybridSearchService(s.GetRequiredService<IUbtService>(),
                s.GetRequiredService<IMemoryService>(),
                s.GetRequiredService<IGraphService>(), s.GetRequiredService<IRankFusion>(),
                s.GetRequiredService<TimeProvider>(),
                // without the embedding, find says vectors_used = false
                s.GetService<IVectorIndex>(), s.GetService<IEmbeddingModel>(), config.Find));
            services.AddSingleton<IHybridSearch>(s => s.GetRequiredService<HybridSearchService>());
            // the prompt push by meaning: find's vectors and model
            services.AddSingleton<IFactMeaning>(s => s.GetRequiredService<HybridSearchService>());
            services.AddSingleton(s => new SimilarFacts(s.GetRequiredService<IFactEmbeddingStore>(),
                s.GetRequiredService<IMemoryService>(),
                s.GetService<IEmbeddingModel>()?.Info.Name, config.SimilarThreshold));
            // near-duplicate check of `fact add`: the query model and the vector index
            services.AddSingleton(s => new NearDuplicates(s.GetRequiredService<IMemoryService>(),
                s.GetService<IEmbeddingModel>(),
                s.GetService<IVectorIndex>(), config.SimilarThreshold, time: s.GetRequiredService<TimeProvider>()));
            // near-duplicate check of an agent's task add: same query model, the task vectors' index
            services.TryAddSingleton(s =>
                new TaskEmbeddingStore(s.GetRequiredService<HubWriter>(), s.GetRequiredService<HubReader>()));
            services.AddSingleton(s => new TaskNearDuplicates(s.GetRequiredService<TaskEmbeddingStore>(),
                s.GetService<IEmbeddingModel>(),
                s.GetService<TaskVectors>()?.Index, config.TaskSimilarThreshold,
                time: s.GetRequiredService<TimeProvider>()));
        }

        if (features.Scheduling)
        {
            services.AddSingleton(s => new HubJobs(s.GetRequiredService<HubWriter>(), s.GetRequiredService<HubReader>(),
                [
                    new RunChecksJob(s.GetRequiredService<IFactChecks>()),
                    new MemoryRescanJob(s.GetRequiredService<IBackFlow>()), .. s.GetServices<IJobRunner>()
                ],
                s.GetRequiredService<TimeProvider>()));
            services.AddSingleton<IHubJobs>(s => s.GetRequiredService<HubJobs>());
        }

        if (features.Memory)
            services.AddSingleton(s => new MemoryActions(s.GetRequiredService<IUbtService>(), config,
                s.GetRequiredService<HubReader>(),
                s.GetRequiredService<ILogger<MemoryActions>>(), s.GetRequiredService<OwnerRule>(),
                s.GetRequiredService<IMemoryService>(),
                s.GetRequiredService<IMemoryDirectories>(), s.GetRequiredService<IMemoryImporter>(),
                s.GetRequiredService<IFactChecks>(),
                s.GetRequiredService<IBackFlow>(), s.GetRequiredService<TimeProvider>(), s.GetService<IGraphService>(),
                s.GetService<NearDuplicates>(),
                s.GetKeyedService<IReadOnlyList<IGraphParser>>(MemoryActions.CitationsKey)));
        services.AddSingleton(s => new MemoryGrpcService(s.GetRequiredService<IUbtService>(),
            s.GetRequiredService<OwnerRule>(), config, s,
            s.GetService<IMemoryService>(),
            s.GetService<IMemoryImporter>(), s.GetService<IGraphService>(), s.GetService<IHybridSearch>(),
            s.GetService<SimilarFacts>(),
            s.GetService<IFactPush>(), s.GetService<IMemoryDirectories>(), s.GetService<IBackFlow>(),
            s.GetService<IAtlasService>(),
            s.GetService<AtlasPushService>(), s.GetService<ISiteService>(), s.GetService<SiteOptions>(),
            s.GetService<MemoryActions>(),
            s.GetService<AtlasRefreshRequests>(), s.GetService<EmbeddingPrewarm>(), s.GetService<FactUsageRecorder>()));
        return services;
    }
}

/// <summary>
///     The check registry, built on first use: resolving check roots reads the file system, and an unreadable root must
///     fail the calls naming a check, never the hub's start. A failed build is retried. It refuses with
///     <see cref="RefusedException" />, so a queued write is set aside instead of an <see cref="IOException" /> stopping
///     the queue.
/// </summary>
internal sealed class LazyCheckRegistry(Func<ICheckRegistry> create) : ICheckRegistry
{
    private readonly Lazy<ICheckRegistry> _registry = new(create, LazyThreadSafetyMode.PublicationOnly);

    private ICheckRegistry Registry
    {
        get
        {
            try
            {
                return _registry.Value;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                throw new RefusedException(
                    $"checks cannot run on this hub: a check root cannot be resolved ({ex.Message}); fix Memory:CheckRoots in the machine config or the hub account's access to it");
            }
        }
    }

    public IReadOnlyList<string> Ids => Registry.Ids;

    public ICheck? Find(string id)
    {
        return Registry.Find(id);
    }
}