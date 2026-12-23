using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Parsing;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>The project parsers over this repository itself.</summary>
public sealed partial class ProjectParserTests
{
    // ------------------------------------------------------------------------------------------------ this repository

    /// <summary>The parsers find what this repository states, counted by the test's own reader.</summary>
    [Fact]
    [Trait("Category", "Integration")]
    public void RealRepo_ProjectsRpcsTablesVerbs_Found()
    {
        using var
            casing = PathKeys.CacheDiskCasing(); // as the Indexer parses: each directory's disk casing listed once
        var root = RealRepository.Root;
        var setup = RealRepository.Setup(OptionsFor(root, "D"));
        var parsers = All(setup);
        var src = Directory.EnumerateFiles(Path.Combine(root, "src"), "*", SearchOption.AllDirectories)
            .Where(f => !f.Replace('\\', '/').Split('/').Any(d => d is "bin" or "obj"))
            .Select(f => TextRefScan.NormalizePath(f)!).ToList();
        Assert.Empty(setup.Catalog.For(root).Problems);

        ParseResult Run(string parser, string file)
        {
            return parsers.Single(p => string.Equals(p.Name, parser, StringComparison.Ordinal))
                .Parse(new ParseInput(file, File.ReadAllText(file), 1, RepoPath: root));
        }

        // the solution's projects, read as XML here
        var slnx = root + "/AgentsHub.slnx";
        var listed = XDocument.Load(slnx).Descendants("Project").Select(p => (string)p.Attribute("Path")!).ToList();
        var projects = Run("slnx", slnx).Edges.Select(e => e.To).ToList();
        Assert.Equal(listed.Count, projects.Count);
        Assert.Equal(listed.Count(p => p.Replace('\\', '/').StartsWith("tests/", StringComparison.Ordinal)),
            projects.Count(p => string.Equals(p.Kind, NodeKinds.TestProject, StringComparison.Ordinal)));

        // every proto a project lists, and its rpcs: one per "rpc" line outside comments
        var protos = projects.Where(p => string.Equals(p.Kind, NodeKinds.SolutionProject, StringComparison.Ordinal))
            .SelectMany(p => Run("csproj", p.Key).Edges.Where(e =>
                string.Equals(e.To.Kind, NodeKinds.File, StringComparison.Ordinal) && e.To.Key.EndsWith(".proto", StringComparison.Ordinal)))
            .Select(e => e.To.Key).Distinct(StringComparer.Ordinal).ToList();
        Assert.NotEmpty(protos);
        Assert.Contains(protos, p => p.EndsWith("/hub.proto", StringComparison.Ordinal));
        var rpcLines = protos.Sum(p => File.ReadLines(p).Count(l => Regex.IsMatch(l, @"^\s*rpc\s+\w+", RegexOptions.NonBacktracking)));
        Assert.True(rpcLines > 0);
        Assert.Equal(rpcLines, protos.Sum(p => Run("proto", p).Edges.Count));

        // the contexts: each one's snapshot, or its tables from its own source
        var contexts = src.Where(f => f.EndsWith(".cs", StringComparison.Ordinal) &&
                                      !f.Contains("/Migrations/", StringComparison.Ordinal)
                                      && Regex.IsMatch(File.ReadAllText(f),
                                          @"class\s+\w+\s*(?:\([^)]*\))?\s*:\s*DbContext\b", RegexOptions.NonBacktracking)).ToList();
        Assert.NotEmpty(contexts);
        Assert.All(contexts, c => Assert.NotEmpty(Run("ef-model", c).Edges));
        // a context with a model snapshot references the snapshot whose [DbContext(typeof(C))] names it
        var snapshots = src.Where(f => f.EndsWith("ModelSnapshot.cs", StringComparison.Ordinal))
            .Select(f => (File: f,
                Context: Regex.Match(File.ReadAllText(f), @"\[DbContext\(typeof\((?:[\w.]+\.)?(?<ctx>\w+)\)\)\]", RegexOptions.NonBacktracking).Groups["ctx"]
                    .Value)).ToList();
        foreach (var c in contexts)
        {
            var name = Regex.Match(File.ReadAllText(c), @"class\s+(?<name>\w+)\s*(?:\([^)]*\))?\s*:\s*DbContext\b", RegexOptions.NonBacktracking).Groups["name"]
                .Value;
            if (snapshots.FirstOrDefault(x => string.Equals(x.Context, name, StringComparison.Ordinal)).File is { } snapshot)
                Assert.Contains(Run("ef-model", c).Edges,
                    e => string.Equals(e.Kind, EdgeKinds.References, StringComparison.Ordinal) && e.To == new NodeRef(NodeKinds.File, snapshot));
        }

        foreach (var snapshot in src.Where(f => f.EndsWith("ModelSnapshot.cs", StringComparison.Ordinal)))
        {
            var named = Regex.Matches(File.ReadAllText(snapshot), @"b\.ToTable\(""(?<table>[^""]+)""", RegexOptions.NonBacktracking)
                .Select(m => m.Groups["table"].Value).Distinct(StringComparer.Ordinal).Count();
            var parsed = Run("ef-model", snapshot);
            Assert.Equal(named,
                parsed.Edges.Count(e => string.Equals(e.Kind, EdgeKinds.Implements, StringComparison.Ordinal) && string.Equals(e.To.Kind, NodeKinds.Table, StringComparison.Ordinal)));
            Assert.Equal(named, parsed.Attrs!.Count); // each table's columns, keys and indexes
            Assert.All(parsed.Attrs, a => AssertModule(a.Json));
        }

        // the CLI's verbs and hook verbs
        var cs = src.Where(f => f.EndsWith(".cs", StringComparison.Ordinal)).ToList();
        var verbMembers = cs.Sum(f => Regex.Count(File.ReadAllText(f),
            @"^\s*(?:(?:public|internal|private)\s+)?static Command \w+\(", RegexOptions.Multiline));
        Assert.True(verbMembers > 0);
        Assert.Equal(verbMembers, cs.Sum(f => Run("cli-verbs", f).Edges.Count(e => string.Equals(e.Kind, EdgeKinds.Implements, StringComparison.Ordinal))));
        var hookMembers = cs.Sum(f =>
            Regex.Count(File.ReadAllText(f), @"^\s*(?:private\s+)?static async Task \w+Async\(HookRun\b", RegexOptions.Multiline));
        Assert.True(hookMembers > 0);
        Assert.Equal(hookMembers, cs.Sum(f => Run("hook-verbs", f).Edges.Count(e => string.Equals(e.Kind, EdgeKinds.Implements, StringComparison.Ordinal))));
        Assert.Contains(cs.SelectMany(f => Run("cli-verbs", f).Edges),
            e => string.Equals(e.To.Kind, NodeKinds.Rpc, StringComparison.Ordinal)); // a verb reaches an rpc
        // every verb's rpc is an rpc of a listed proto, at 1/n for a name n services declare
        var rpcs = protos.SelectMany(p => Run("proto", p).Edges).Select(e => e.To.Key).ToList();
        var verbEdges = cs.SelectMany(f => Run("cli-verbs", f).Edges.Concat(Run("hook-verbs", f).Edges))
            .Where(e => string.Equals(e.To.Kind, NodeKinds.Rpc, StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(verbEdges);
        Assert.All(verbEdges, e =>
        {
            Assert.Contains(e.To.Key, rpcs, StringComparer.Ordinal);
            var name = e.To.Key[(e.To.Key.LastIndexOf('.') + 1)..];
            Assert.Equal(1.0 / rpcs.Count(r => r.EndsWith("." + name, StringComparison.Ordinal)), e.Confidence, 6);
        });
        // one verb, one key: no two members (two files, two classes) on one node
        var verbKeys = cs.SelectMany(f => Run("cli-verbs", f).Edges.Where(e => string.Equals(e.Kind, EdgeKinds.Implements, StringComparison.Ordinal)))
            .Select(e => e.To.Key).ToList();
        Assert.Equal(verbKeys.Count, verbKeys.Distinct(StringComparer.Ordinal).Count());

        // every logged entity's table is found, and writes the change log
        var logged = cs.SelectMany(f => Run("log-entities", f).Edges).ToList();
        Assert.Equal(cs.Sum(f => Regex.Count(File.ReadAllText(f), @"^\[LogEntity\(""", RegexOptions.Multiline)),
            logged.Count);
        Assert.Equal(cs.Sum(f => Regex.Count(File.ReadAllText(f), @"^[ \t]*\[LogEntity\(""", RegexOptions.Multiline)),
            logged.Count); // at any indentation
        Assert.All(logged, e => Assert.DoesNotContain("@entity:", e.From.Key, StringComparison.Ordinal));
        Assert.All(logged,
            e => Assert.Equal(new NodeRef(NodeKinds.Table, root + "@log_Change"),
                e.To)); // the declared change-log table

        // the spec defines its decisions: the numbered items under its decision headings, counted here
        var defined = Run("decision-citations", root + "/docs/spec.md").Edges;
        Assert.True(defined.Count > 80);
        Assert.Equal(DecisionItems(root + "/docs/spec.md"), defined.Count);
        foreach (var d in (string[])["D84", "D85", "D86"])
            Assert.Contains(defined, e => e.To == new NodeRef(NodeKinds.Decision, root + "@" + d));
    }

    /// <summary>A module is a project name.</summary>
    private static void AssertModule(string attrsJson)
    {
        using var doc = JsonDocument.Parse(attrsJson);
        var (module, prefix) = (doc.RootElement.GetProperty("module").GetString(),
            doc.RootElement.GetProperty("prefix").GetString());
        Assert.Matches(@"^AgentsHub\.\w+$", module);
        if (string.Equals(prefix, "mem_", StringComparison.Ordinal))
            Assert.Equal("AgentsHub.Memory", module);
    }

    /// <summary>The numbered items under the spec's decision headings, counted by the test's own reader.</summary>
    private static int DecisionItems(string spec)
    {
        var heading = false;
        var items = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(spec))
            if (Regex.Match(line, @"^#{1,3}\s+(?<title>.*)$", RegexOptions.NonBacktracking) is { Success: true } h)
                heading = Regex.IsMatch(h.Groups["title"].Value, @"\bDecisions\b",
                    RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
            else if (heading && Regex.Match(line, @"^(?<n>\d+)\.\s+", RegexOptions.NonBacktracking) is { Success: true } item)
                items.Add(item.Groups["n"].Value);
        return items.Count;
    }
}
