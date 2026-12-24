using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Atlas.Tests;

public sealed class CafeTree : IDisposable
{
    private readonly Lock _gate = new();
    private (long Org, AtlasSnapshot Snapshot)? _built;

    public CafeTree()
    {
        Root = Directory.CreateTempSubdirectory("atlas-cafe-").FullName;
        var fixtures = Path.Combine(RepoRoot.Find(), "tests", "AgentsHub.Graph.Tests", "Fixtures");
        Home = TextRefScan.NormalizePath(Path.Combine(Root, "home"))!;
        Repo = TextRefScan.NormalizePath(Path.Combine(Root, "repo"))!;
        foreach (var (from, to) in new[]
                 {
                     (Path.Combine(fixtures, "harness", "home"), Home),
                     (Path.Combine(fixtures, "project", "repo"), Repo)
                 })
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(from, f)
                    .Replace("CLAUDE.fixture.md", "CLAUDE.md", StringComparison.Ordinal);
                var target = Path.Combine(to, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, File.ReadAllText(f).Replace("{{HOME}}", Home, StringComparison.Ordinal));
            }
    }

    public string Root { get; }
    public string Home { get; }
    public string Repo { get; }

    public void Dispose()
    {
        TempDirs.DeleteTree(Root);
    }

    /// <summary>
    ///     The snapshot of the tree for the personal organisation <paramref name="personal" />, built on first use. Every host
    ///     copies one
    ///     template, so the id is the same for all; another id is a broken premise and throws.
    /// </summary>
    public AtlasSnapshot SnapshotFor(long personal)
    {
        lock (_gate)
        {
            _built ??= (personal, AtlasSnapshot.Build(Sources(personal), CancellationToken.None));
            if (_built.Value.Org != personal)
                throw new InvalidOperationException(
                    $"the Cafe snapshot was built for organisation {_built.Value.Org}, asked for {personal}");
            return _built.Value.Snapshot;
        }
    }

    private AtlasSources Sources(long personal)
    {
        var harness = new HarnessOptions(
            Home, Home + "/cafe-tools", "shared", [Home + "/profile/settings.json"],
            [Home + "/cafe-tools/hookhost/hooks.manifest.json"],
            new HookHostShape("run", "event", "--member", "brewhost", ["hook-timer"]),
            [Home + "/profile/hooks"], [Home + "/profile/skills"], [Home + "/profile/agents"], ["cell"],
            [Home + "/profile/rules"], Home + "/cafe-tools/shared/hooks/rule-registry.js", [Home + "/.claude.json"],
            [Home + "/projects/espresso"], [new HarnessPlugin("latte", Home + "/plugins/latte")]);
        var project = new ProjectOptions([Repo], ["tests"], "LogEntity", "log_Change", "HookRun",
            "Q", "docs/spec.md", "Decisions");
        return new AtlasSources(new AtlasOptions(harness, project, personal, [new IndexRoot(Repo, personal)]));
    }
}