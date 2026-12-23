using AgentsHub.Graph;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.Sessions;

namespace AgentsHub.Atlas;

/// <summary>
/// The Atlas's parsers and their catalogs, one set per hub; the Indexer takes both catalogs before a run that
/// touches a path they cover.
/// </summary>
public sealed class AtlasSources
{
    /// <param name="extra">Parsers run after the Atlas's own, for tests; their origins are no push origins.</param>
    /// <param name="listing">Lists a tree's files without ignored ones; null = the walk.</param>
    public AtlasSources(AtlasOptions options, IReadOnlyList<IGraphParser>? extra = null, IRepoFiles? listing = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var repos = options.Repos.Select(r => r with { Path = Path.GetFullPath(r.Path) }).ToList();
        var repoPaths = repos.Select(r => r.Path).ToList();
        Options = options;
        Listing = listing;
        Harness = new HarnessSetup(options.Harness with { ProjectRoots = repoPaths });
        Project = new ProjectSetup(options.Project with { Repos = repoPaths }, listing: listing);
        Parsers =
        [
            new SettingsHooksParser(Harness), new HookCalleesParser(Harness), new SkillsParser(Harness),
            new AgentsParser(Harness),
            new RulesParser(Harness), new McpConfigParser(Harness), new ClaudeMdParser(Harness),
            new ConfigsParser(Harness),
            new SlnxParser(Project), new CsprojParser(Project), new ProtoParser(Project), new EfModelParser(Project),
            new LogEntitiesParser(Project),
            new CliVerbsParser(Project), new HookVerbsParser(Project), new DecisionCitationsParser(Project),
            new DeployScriptParser(Project),
            new HookWiringParser(Harness, Project),
            new C4Parser(Project), new PlannedParser(Project),
            new ScenariosParser(Project),
            new SessionSummaryParser(options.Project.SessionSources),
            .. extra ?? []
        ];
        Snapshots = [Harness, Project];
        var h = Harness.Options;
        var harnessDirs = (h.ToolsRoot is null ? [] : new[] { h.ToolsRoot }).Concat(h.ScriptRoots ?? [])
            .Concat(h.SkillRoots ?? [])
            .Concat(h.AgentRoots ?? []).Concat(h.RuleRoots ?? []).Concat((h.Plugins ?? []).Select(p => p.Dir))
            .Select(d => new IndexRoot(Path.GetFullPath(d), options.HarnessOrgId));
        Roots = Nest([.. repos, .. harnessDirs]);
        Configured =
        [
            .. (h.SettingsFiles ?? []).Concat(h.HookManifests ?? [])
            .Concat(h.RuleRegistry is null ? [] : [h.RuleRegistry]).Concat(h.McpConfigFiles ?? [])
            .Concat(new[] { options.Project.PlannedFile, options.Project.ScenariosFile }.OfType<string>())
            .Select(Path.GetFullPath).Distinct(HarnessText.PathComparer)
        ];
        var files = Configured.Where(f => !Roots.Any(r => Under(f, r.Path))).ToList();
        Files = files.Count == 0
            ? null
            : new IndexRequest([
                .. files.Select(f => Path.GetDirectoryName(f) ?? f).Distinct(HarnessText.PathComparer)
                    .Select(d => new IndexRoot(d, options.HarnessOrgId))
            ], files);
    }

    public AtlasOptions Options { get; }

    /// <summary>How the push lists a tree's files; null = the walk.</summary>
    public IRepoFiles? Listing { get; }

    /// <summary>Every configured file; one inside a tree is read with it even when Listing omits it.</summary>
    public IReadOnlyList<string> Configured { get; }

    public HarnessSetup Harness { get; }

    public ProjectSetup Project { get; }

    public IReadOnlyList<IGraphParser> Parsers { get; }

    public IReadOnlyList<IParserSnapshot> Snapshots { get; }

    /// <summary>
    ///     The trees of a full run, each once; a nested tree is excluded from the outer one, so a file keeps the
    ///     innermost tree's organisation.
    /// </summary>
    public IReadOnlyList<IndexRoot> Roots { get; }

    /// <summary>
    /// Configured files outside every tree, as a batch rooted at their folders: a full run over the home folder would
    /// read everything in it. Null when there is none.
    /// </summary>
    public IndexRequest? Files { get; }

    private static List<IndexRoot> Nest(List<IndexRoot> roots)
    {
        var unique = new List<IndexRoot>();
        // lazy: each root is tested against the roots kept before it
        foreach (var r in roots.Where(r => !unique.Any(u => string.Equals(Key(u.Path), Key(r.Path), HarnessText.PathComparison))))
            unique.Add(r);
        return
        [
            .. unique.Select(r =>
            {
                var inner = unique.Where(o => o != r && Under(o.Path, r.Path))
                    .Select(o => Path.GetRelativePath(r.Path, o.Path).Replace('\\', '/')).ToList();
                return inner.Count == 0 ? r : r with { Exclude = [.. r.Exclude ?? [], .. inner] };
            })
        ];
    }

    private static string Key(string path)
    {
        return PathKeys.Canonical(path) ?? path;
    }

    private static bool Under(string path, string directory)
    {
        return HarnessText.IsUnder(path, directory);
    }
}
