namespace AgentsHub.EndToEnd.Tests;

/// <summary>Each test runs a hub of its own.</summary>
public sealed class CliListTests : CliTestBase
{
    [Fact]
    public async Task MultiIdClose_WithOneUnknownId_ClosesNothing()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        await AghubAsync(hub.PipeName, "add", "--title", "a");
        await AghubAsync(hub.PipeName, "add", "--title", "b");
        var before = (await hub.LogAsync()).Count;

        var close = await AghubAsync(hub.PipeName, "close", "DM-1", "DM-9", "2", "--outcome", "x", "--write");

        Assert.Equal(1, close.Exit);
        Assert.StartsWith("error: ", close.Error);
        Assert.Equal("tasks[2]{id,status,p,size,title}:\n  DM-1,open,P2,null,a\n  DM-2,open,P2,null,b\n",
            (await AghubAsync(hub.PipeName, "list", "--status", "all")).Out);
        Assert.Equal(before, (await hub.LogAsync()).Count);
    }

    [Fact]
    public async Task List_MoreLine_CarriesAfterId_NoSkip()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        await hub.Client.ProjectAddAsync(
            new ProjectAddRequest { Envelope = TestHub.Owner, Key = "APP", Name = "App" },
            cancellationToken: TestContext.Current.CancellationToken);
        foreach (var key in new[] { "DM", "APP" })
            foreach (var i in Enumerable.Range(1, 3))
                await hub.Client.AddAsync(
                    new AddRequest { Envelope = TestHub.Owner, ProjectKey = key, Title = $"{key} {i}" },
                    cancellationToken: TestContext.Current.CancellationToken);

        // outside every project; a page of 3 ends between the two tasks numbered 2 (order: number, then id)
        const string Outside = @"C:\work\elsewhere";
        var seen = new List<string>();
        string[] args = ["list", "--status", "all", "--limit", "3", "--cwd", Outside];
        for (var pages = 0; pages < 5; pages++)
        {
            var run = await AghubInAsync(hub.PipeName, null, args);
            Assert.Equal(0, run.Exit);
            var lines = run.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            seen.AddRange(lines.Where(l => l.StartsWith("  ", StringComparison.Ordinal))
                .Select(l => l.Trim().Split(',')[0]));
            var more = lines.SingleOrDefault(l => l.StartsWith("more: ", StringComparison.Ordinal));
            if (more is null)
                break;
            Assert.Contains(" --after-id ", more);
            args =
            [
                .. more[(more.IndexOf("aghub ", StringComparison.Ordinal) + "aghub ".Length)..].Split(' ')
                    .Select(a => a.Trim('"', '\''))
            ];
        }

        Assert.Equal(["DM-1", "APP-1", "DM-2", "APP-2", "DM-3", "APP-3"], seen);
    }
}
