using System.Text.RegularExpressions;
using AgentsHub.Graph.Parsing.Project;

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

    /// <summary>The shapes a declaration or a call of an rpc's member takes in C#; the expected names are written out, the oracle agrees.</summary>
    [Theory]
    [InlineData("    Task ClaimAsync();", "Claim")]
    [InlineData("\tprivate static async Task<Dictionary<string, List<int>>> ClaimAsync(int a)", "Claim")]
    [InlineData("    public override Task<int[]?> ClaimAsync (CancellationToken ct)", "Claim")]
    [InlineData("    internal sealed override Core.Reply ClaimAsync<TKey, TValue>(TKey k)", "Claim")]
    [InlineData("    public Task<Reply>\n        ClaimAsync(Request r)", "Claim")] // the name on a line of its own
    [InlineData("    public\n    virtual Task ClaimAsync(\n        Request r)", "Claim")]
    [InlineData("    Task ClaimAsync();\n    Task ListAsync();\n    Task ClaimAsync(int a);", "Claim,List,Claim")]
    [InlineData("        return await ClaimAsync(r);", "Claim")] // a call reads like a declaration with two type words
    [InlineData("Task ClaimAsync();", "")] // not indented: no member
    [InlineData("    client.ClaimAsync(r);", "")]
    [InlineData("    var x = ClaimAsync(r);", "")]
    [InlineData("    Task ClaimAllAsync();", "")]
    [InlineData("    Task ReClaimAsync();", "")]
    [InlineData("    Task Claim();", "")]
    [InlineData("    Task<(int, string)> ClaimAsync();", "")] // a tuple: parentheses are no part of the type here
    [InlineData("    Task ClaimAsync;", "")]
    public void RpcMemberDeclaration_Shapes_NamesFound_AsBacktracking(string code, string names)
    {
        var found = Found(ProjectCatalog.RpcMemberDeclaration(["Claim", "List"]), code);

        Assert.Equal(names, string.Join(',', found.Select(f => f.Name)));
        Assert.Equal(Found(Backtracking(["Claim", "List"], Regex.InfiniteMatchTimeout), code), found);
    }
}
