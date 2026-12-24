namespace AgentsHub.EndToEnd.Tests;

/// <summary>Each test runs a hub of its own.</summary>
public sealed class CliIdTests : CliTestBase
{
    [Fact]
    public async Task LowercaseIds_WorkInEveryVerb_RepliesEchoTheCanonicalId()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        await AghubAsync(hub.PipeName, "add", "--title", "a");
        await AghubAsync(hub.PipeName, "add", "--title", "b");

        Assert.Contains("id: DM-1\n", Ok(await AghubAsync(hub.PipeName, "show", "dm-1")).Item2);
        Assert.Equal((0, "updated: DM-1 rev 2\n"),
            Ok(await AghubAsync(hub.PipeName, "update", "dm-1", "--rev", "1", "--title", "c")));
        Assert.Equal((0, "noted: DM-1\n"), Ok(await AghubAsync(hub.PipeName, "note", "dm-1", "--text", "n")));
        Assert.Equal((0, "claimed: DM-1\n"), Ok(await AghubAsync(hub.PipeName, "claim", "dm-1")));
        Assert.Equal((0, "released: DM-1\n"), Ok(await AghubAsync(hub.PipeName, "release", "dm-1")));
        Assert.StartsWith("linked: DM-1 blocks DM-2 ",
            Ok(await AghubAsync(hub.PipeName, "link", "dm-1", "blocks", "dm-2")).Item2);
        Assert.Equal((0, "closed[1]{id,status}:\n  DM-1,done\n"),
            Ok(await AghubAsync(hub.PipeName, "close", "dm-1", "--outcome", "o", "--where", "w", "--write")));
    }

    [Fact]
    public async Task StaleRevision_Exit1WithReReadHint()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        // added through the rpc: only the verbs under test spawn the built aghub
        await hub.Client.AddAsync(new AddRequest { Envelope = TestHub.Owner, Title = "a" },
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((0, "updated: DM-1 rev 2\n"),
            Ok(await AghubAsync(hub.PipeName, "update", "DM-1", "--rev", "1", "--title", "b")));

        var stale = await AghubAsync(hub.PipeName, "update", "DM-1", "--rev", "1", "--title", "c");

        Assert.Equal((1, "error: DM-1 changed since rev 1 - re-read with aghub show DM-1\n"),
            (stale.Exit, stale.Error));
        Assert.Contains("title: b\n", (await AghubAsync(hub.PipeName, "show", "DM-1")).Out);
    }

    [Fact]
    public async Task HubDown_ReadExits2()
    {
        var down = await AghubAsync($"agents-hub-test-{Guid.NewGuid():N}", "ready");

        Assert.Equal(2, down.Exit);
        Assert.StartsWith("error: hub unavailable", down.Error);
        Assert.Equal("", down.Out);
    }
}
