using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing.Project;
using AgentsHub.Graph.Parsing.TextRefs;

namespace AgentsHub.Graph.Tests;

/// <summary>The rpc-member pattern is linear on blanked text and matches what a backtracking pattern matches.</summary>
public sealed class RpcMemberDeclarationTests
{
    /// <summary>The backtracking form: the oracle the pattern must agree with.</summary>
    private static Regex Backtracking(IEnumerable<string> rpcs, TimeSpan timeout)
    {
        return new Regex(
            @"^[ \t]+(?:(?:public|internal|private|protected|static|async|override|virtual|sealed)\s+)*[\w<>\[\],.? ]+\s+("
            + string.Join('|', rpcs.Select(Regex.Escape)) + @")Async\s*(?:<[^>]*>)?\(", RegexOptions.Multiline,
            timeout);
    }

    private static List<(int Index, string Name)> Found(Regex r, string text)
    {
        return [.. r.Matches(text).Select(m => (m.Index, m.Groups[1].Value))];
    }

    [Fact]
    public void RpcMemberDeclaration_Declarations_NamesInGroupOne()
    {
        const string text = """
                            public interface IHub
                            {
                                Task<Reply> ClaimAsync(Request r, CancellationToken ct);
                                public async Task<IReadOnlyList<int>> ListAsync<T>(Request r) => [];
                            }
                                var x = ClaimAsync(r);
                            """;

        var found = Found(ProjectCatalog.RpcMemberDeclaration(["Claim", "List"]), text);

        Assert.Equal(["Claim", "List"], found.Select(f => f.Name));
        Assert.Equal(Found(Backtracking(["Claim", "List"], Regex.InfiniteMatchTimeout), text), found);
    }

    /// <summary>A long blanked run after an indent: backtracking tries every split, the non-backtracking engine is linear.</summary>
    [Fact]
    public void RpcMemberDeclaration_BlankedRun_NonBacktrackingNoMatch()
    {
        var text = "    a" + new string(' ', 20_000) + "b\n";
        Assert.Throws<RegexMatchTimeoutException>(() =>
            Backtracking(["Claim"], TimeSpan.FromMilliseconds(50)).Count(text));

        var regex = ProjectCatalog.RpcMemberDeclaration(["Claim"]);

        Assert.True(regex.Options.HasFlag(RegexOptions.NonBacktracking), regex.Options.ToString());
        Assert.Equal(0, regex.Count(text));
    }

    /// <summary>Over every C# file of this repository's src that names an rpc.</summary>
    [Fact]
    [Trait("Category", "Integration")]
    public void RpcMemberDeclaration_RealRepo_SameMatchesAsBacktracking()
    {
        var root = TextRefScan.NormalizePath(RepoRoot.Find())!;
        ProjectCatalog catalog;
        using (PathKeys.CacheDiskCasing())
        {
            catalog = ProjectCatalog.Read(new ProjectOptions([root], ["tests"]));
        }

        var rpcs = catalog.For(root).Rpcs.Keys.ToList();
        Assert.NotEmpty(rpcs);
        var oracle = Backtracking(rpcs, Regex.InfiniteMatchTimeout);
        var regex = ProjectCatalog.RpcMemberDeclaration(rpcs);
        var named = new Regex(@"\b(?:" + string.Join('|', rpcs.Select(Regex.Escape)) + @")Async\b",
            RegexOptions.NonBacktracking);
        var files = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Replace('\\', '/').Split('/').Any(d => d is "bin" or "obj"))
            .Select(f => ProjectText.Blank(File.ReadAllText(f)))
            .Where(t => named.IsMatch(t)).ToList();
        var facts = catalog.For(root);
        var code = facts.Files.Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && facts.IsCode(f))
            .Where(f => new FileInfo(f).Length <= Indexer.MaxFileBytes)
            .Select(f => ProjectText.Blank(File.ReadAllText(f)))
            .Where(t => named.IsMatch(t)).ToList();
        // the oracle costs seconds a file: once per distinct text, all texts in one pass over the cores, longest first
        var oracleOf = Partitioner.Create(
                files.Concat(code).Distinct(StringComparer.Ordinal).OrderByDescending(t => t.Length).ToList(), true)
            .AsParallel().Select(t => (Text: t, Found: Found(oracle, t)))
            .ToDictionary(p => p.Text, p => p.Found, StringComparer.Ordinal);

        var compared = files.AsParallel().Select(t => (Old: oracleOf[t], New: Found(regex, t))).ToList();

        Assert.True(compared.Count(c => c.New.Count > 0) >= 10, "too few declaring files to compare");
        Assert.All(compared, c => Assert.Equal(c.Old, c.New));

        // the catalog's members against what the oracle derives from the code files (.cs within the Indexer's size cap)
        var expected = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var blank in code)
        {
            var found = oracleOf[blank].Select(x => x.Name).Distinct(StringComparer.Ordinal).ToList();
            var types = TypeName().Matches(blank).Select(m => m.Groups[1].Value).ToList();
            foreach (var n in found)
                foreach (var ty in types)
                    (expected.TryGetValue(n, out var set)
                        ? set
                        : expected[n] = new SortedSet<string>(StringComparer.Ordinal)).Add(ty);
        }

        Assert.NotEmpty(expected);
        Assert.Equal(
            expected.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + ": " + string.Join(",", p.Value)),
            facts.OwnMembers.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p =>
                p.Key + ": " + string.Join(",", p.Value.Order(StringComparer.Ordinal))));
    }

    /// <summary>The catalog's type-name pattern (<c>ProjectCatalog.TypeName</c>), copied for the oracle.</summary>
    private static Regex TypeName()
    {
        return new Regex(@"\b(?:class|record|interface|struct)\s+(\w+)", RegexOptions.None, Regex.InfiniteMatchTimeout);
    }
}
