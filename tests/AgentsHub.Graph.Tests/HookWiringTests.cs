using System.Text.Json;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>A settings hook that runs <c>&lt;assembly&gt; hook &lt;verb&gt;</c> runs the verb the fixture declares.</summary>
public sealed class HookWiringTests : IDisposable, IClassFixture<HookWiringCafeRead>
{
    internal static readonly string Repo =
        TextRefScan.NormalizePath(Path.Combine(AppContext.BaseDirectory, "Fixtures", "project", "repo"))!;

    private readonly HookWiringCafeRead _cafe;
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "hook-wiring-" + Guid.NewGuid().ToString("N"));

    public HookWiringTests(HookWiringCafeRead cafe)
    {
        _cafe = cafe;
        Directory.CreateDirectory(_tmp);
    }

    private string Settings => TextRefScan.NormalizePath(Path.Combine(_tmp, "settings.json"))!;

    public void Dispose()
    {
        TempDirs.DeleteTree(_tmp);
    }

    private (HarnessSetup Harness, ProjectSetup Project) Setups(string settings)
    {
        File.WriteAllText(Settings, settings);
        var harness = new HarnessSetup(new HarnessOptions(_tmp, SettingsFiles: [Settings]));
        _ = harness.Refresh();
        return (harness, _cafe.Project);
    }

    [Fact]
    public void SettingsCommand_RunsTheRepositorysHookVerb_KeyedAsSettingsHooksKeysIt()
    {
        var exe = JsonSerializer.Serialize($"\"{TextRefScan.NormalizePath(_tmp)}/cafe bin/cafe.exe\" hook end");
        var (harness, project) = Setups($$"""
                                          {
                                            "hooks": {
                                              "SessionStart": [ { "hooks": [ { "type": "command", "command": "cafe hook session-start", "timeout": 2 } ] } ],
                                              "SessionEnd": [ { "hooks": [
                                                { "type": "command", "command": {{exe}} },
                                                { "type": "command", "command": "CAFE.EXE", "args": ["hook", "brew"] } ] } ],
                                              "Stop": [ { "hooks": [
                                                { "type": "command", "command": "jq -r .reason" },
                                                { "type": "command", "command": "cafe find hook" } ] } ]
                                            }
                                          }
                                          """);
        var input = new ParseInput(Settings, File.ReadAllText(Settings), 1);
        var wiring = new HookWiringParser(harness, project);
        Assert.Equal("hook-wiring", wiring.Name);
        Assert.True(wiring.Accepts(Settings));
        Assert.False(wiring.Accepts(Path.Combine(_tmp, "other.json")));

        var result = wiring.Parse(input);

        var hooks = new SettingsHooksParser(harness).Parse(input).Edges.Where(e => e.From.Kind == NodeKinds.File)
            .ToDictionary(e => e.Line!.Value, e => e.To);
        Assert.Equal(
        [
            $"{hooks[3]} -runs-> hook-verb:{Repo}@cafe hook session-start @3 x1",
            $"{hooks[5]} -runs-> hook-verb:{Repo}@cafe hook end @5 x1",
            $"{hooks[6]} -runs-> hook-verb:{Repo}@cafe hook brew @6 x1" // a verb no code declares: kept, unresolved
        ], result.Edges.Select(e => $"{e.From} -{e.Kind}-> {e.To} @{e.Line} x{e.Confidence}"));
        Assert.Equal([("cafe hook session-start", false), ("cafe hook end", false), ("cafe hook brew", true)],
            result.Nodes.Where(n => n.Ref.Kind == NodeKinds.HookVerb).Select(n => (n.Label, n.IsUnresolved!.Value)));
        Assert.Equal(5,
            hooks.Count); // "jq" is no assembly of the repository; in "cafe find hook" no verb follows "hook"
    }

    [Fact]
    public void HookProgramBesideTheAssembly_RunsTheSameVerb()
    {
        var (harness, project) = Setups("""
                                        { "hooks": { "SessionStart": [ { "hooks": [
                                          { "type": "command", "command": "C:/bin/cafe-hook.exe session-start" },
                                          { "type": "command", "command": "cafe-hook" },
                                          { "type": "command", "command": "tea-hook session-start" } ] } ] } }
                                        """);

        var result = new HookWiringParser(harness, project).Parse(new ParseInput(Settings, File.ReadAllText(Settings), 1));

        // no verb, and no assembly "tea" in the repository: neither is wired
        Assert.Equal([$"hook-verb:{Repo}@cafe hook session-start"], result.Edges.Select(e => e.To.ToString()));
    }

    [Fact]
    public void TwoClonesDeclareTheVerb_EachAtHalfConfidence()
    {
        File.WriteAllText(Settings,
            """{ "hooks": { "SessionStart": [ { "hooks": [ { "type": "command", "command": "cafe hook session-start" } ] } ] } }""");
        var harness = new HarnessSetup(new HarnessOptions(_tmp, SettingsFiles: [Settings]));
        _ = harness.Refresh();
        var result =
            new HookWiringParser(harness, _cafe.TwoClones).Parse(
                new ParseInput(Settings, File.ReadAllText(Settings), 1));
        Assert.Equal([0.5, 0.5], result.Edges.Select(e => e.Confidence));
        Assert.Equal(2, result.Edges.Select(e => e.To.Key).Distinct().Count());
    }

    [Fact]
    public void UnparseableSettings_Throws_AsSettingsHooksDoes()
    {
        var (harness, project) = Setups("""{ "hooks": [] }""");
        var ex = Assert.Throws<FormatException>(() =>
            new HookWiringParser(harness, project).Parse(new ParseInput(Settings, File.ReadAllText(Settings), 1)));
        Assert.Contains("'hooks' is a Array", ex.Message, StringComparison.Ordinal);
    }
}

/// <summary>The setups of the Cafe fixture and of two clones of it, read once.</summary>
public sealed class HookWiringCafeRead : IDisposable
{
    private readonly string _clones =
        Path.Combine(Path.GetTempPath(), "hook-wiring-clone-" + Guid.NewGuid().ToString("N"));

    public HookWiringCafeRead()
    {
        var clone = Path.Combine(_clones, "clone");
        CopyTree(HookWiringTests.Repo, clone);
        Project = Read([HookWiringTests.Repo]);
        TwoClones = Read([HookWiringTests.Repo, clone]);
    }

    public ProjectSetup Project { get; }

    public ProjectSetup TwoClones { get; }

    public void Dispose()
    {
        TempDirs.DeleteTree(_clones);
    }

    private static ProjectSetup Read(string[] repos)
    {
        var project = new ProjectSetup(new ProjectOptions(repos, ["tests"], HookRunType: "HookRun"));
        _ = project.Refresh();
        return project;
    }

    private static void CopyTree(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
