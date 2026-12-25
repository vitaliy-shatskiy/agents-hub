namespace AgentsHub.Graph.Tests;

public sealed class StartNodesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Nodes in the order they were made, ids from 1.</summary>
    private static List<NodeView> Made(params IEnumerable<string> refs)
    {
        return [.. refs.Select((r, i) => new NodeView(i + 1, new NodeRef(r.Split(':')[0], r.Split(':')[1]), r, 1, null, false))];
    }

    private static IEnumerable<string> Many(string kind, int count, int from = 1)
    {
        return Enumerable.Range(from, count).Select(i => $"{kind}:{kind}-{i}");
    }

    /// <summary>What is found of <paramref name="nodes" /> when the ones named hidden are not seen, and the pages asked.</summary>
    private static async Task<(string Found, List<string> Asked)> FindAsync(List<NodeView> nodes, string hidden = "-")
    {
        var asked = new List<string>();
        var found = await StartNodes.FindAsync((kind, below, _) =>
        {
            asked.Add(kind);
            return Task.FromResult<IReadOnlyList<NodeView>>(
            [
                .. nodes.Where(n => string.Equals(n.Ref.Kind, kind, StringComparison.Ordinal) && !(n.Id >= below))
                    .OrderByDescending(n => n.Id).Take(StartNodes.PageSize)
            ]);
        }, (page, _) => Task.FromResult<IReadOnlyList<NodeView>>(
            [.. page.Where(n => !n.Ref.Key.StartsWith(hidden, StringComparison.Ordinal))]), Ct);
        return (string.Join(' ', found.Select(n => n.Ref)), asked);
    }

    [Fact]
    public async Task Find_EmptyGraph_Nothing()
    {
        Assert.Equal("", (await FindAsync([])).Found);
    }

    [Fact]
    public async Task Find_TasksFillTheList_NewestSix_NoOtherKindIsRead()
    {
        var (found, asked) = await FindAsync(Made([.. Many("task", 7), "file:new.cs"]));

        Assert.Equal("task:task-7 task:task-6 task:task-5 task:task-4 task:task-3 task:task-2", found);
        Assert.Equal(["task"], asked);
    }

    [Fact]
    public async Task Find_FewTasks_ThenFactsCardsFiles_ThenTheOtherKindsByName()
    {
        var (found, _) = await FindAsync(
            Made("skill:s", "doc:d", "file:f", "card:c", "fact:F-1", "task:T-1", "task:T-2"));

        Assert.Equal("task:T-2 task:T-1 fact:F-1 card:c file:f doc:d", found);
    }

    /// <summary>What lies behind twenty pages of a kind is not looked for, and the next kind is still read.</summary>
    [Theory]
    [InlineData(98, "fact:old file:f", 1)]
    [InlineData(99, "fact:old file:f", 2)] // a full page: the next one is asked, and is empty
    [InlineData(1999, "fact:old file:f", 20)]
    [InlineData(2000, "file:f", 20)]
    public async Task Find_NewestNotSeen_OlderOneWithinTwentyPages(int hidden, string expected, int pages)
    {
        var (found, asked) = await FindAsync(Made(["fact:old", .. Many("fact", hidden), "file:f"]), "fact-");

        Assert.Equal(expected, found);
        Assert.Equal(pages, asked.Count(k => string.Equals(k, "fact", StringComparison.Ordinal)));
    }
}
