using static AgentsHub.EndToEnd.Tests.GraphqlFactKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>"What changed in the source" of a stale fact: commit and diff, hunks ranked by the fact's own terms.</summary>
public sealed class GraphqlFactSourceTests
{
    [Fact]
    public async Task SourceChanges_StaleFact_CommitAndDiff()
    {
        var (h, fact, hash, _) = await StaleCitingFactAsync("The settings live in {file}.", i => $"line {i}",
            i => i == 10 ? "line ten changed" : $"line {i}");
        await using var _h = h;

        var body = await h.QueryAsync(SourceQuery, new { d = fact.DisplayId });

        NoErrors(body);
        var change = Assert.Single(body!["data"]!["fact"]!["sourceChanges"]!.AsArray())!;
        Assert.Null(change["problem"]);
        var commit = Assert.Single(change["commits"]!.AsArray())!;
        Assert.Equal((hash, "second"), (commit["hash"]!.GetValue<string>(), commit["subject"]!.GetValue<string>()));
        Assert.Contains("+line ten changed", Assert.Single(change["hunks"]!.AsArray())!["text"]!.GetValue<string>(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task SourceChanges_RankedByTheFactsOwnTerms()
    {
        var (h, fact, _, _) = await StaleCitingFactAsync("Memory:RescanMinutes in {file} sets the rescan period.",
            i => i == 35 ? "int RescanMinutes = 5;" : $"line {i}",
            i => i switch { 5 => "line five changed", 35 => "int RescanMinutes = 10;", _ => $"line {i}" });
        await using var _h = h;

        var change =
            (await h.QueryAsync(SourceQuery, new { d = fact.DisplayId }))!["data"]!["fact"]!["sourceChanges"]![0]!;

        Assert.Contains("RescanMinutes", change["terms"]!.AsArray().Select(t => t!.GetValue<string>()));
        var hunks = change["hunks"]!.AsArray();
        Assert.Equal(2, hunks.Count);
        Assert.Equal(["RescanMinutes"], hunks[0]!["matched"]!.AsArray().Select(t => t!.GetValue<string>()));
        Assert.False(hunks[0]!["collapsed"]!.GetValue<bool>());
        Assert.True(hunks[1]!["collapsed"]!.GetValue<bool>());
    }
}
