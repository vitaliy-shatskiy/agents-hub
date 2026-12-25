namespace AgentsHub.EndToEnd.Tests;

public sealed class CliTests : CliTestBase
{
    // the seam: the executable's start, its streams in UTF-8, its environment and its own connection to the pipe
    [Fact]
    public async Task AddNoteClaimClose_ThroughTheExe()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        var seeded = (await hub.LogAsync()).Count;

        // an agent's add on a hub without search is created and says the duplicate check did not run
        Assert.Equal(
            (0,
                "created: DM-1\nthe near-duplicate check did not run: search is not enabled on this hub (Search:Enabled)\n"),
            Ok(await AghubExeAsync(hub.PipeName, "add", "--title", "Größe", "--size", "S")));
        Assert.Equal((0, "noted: DM-1\n"),
            Ok(await AghubExeAsync(hub.PipeName, "note", "DM-1", "--text", "hello, world")));
        Assert.Equal((0, "claimed: DM-1\n"), Ok(await AghubExeAsync(hub.PipeName, "claim", "DM-1")));
        var claimed = await AghubExeAsync(hub.PipeName, "show", "DM-1");
        Assert.Contains("claimed_by: e2e-session\n", claimed.Out);
        Assert.Equal((0, "closed[1]{id,status}:\n  DM-1,done\n"),
            Ok(await AghubExeAsync(hub.PipeName, "close", "DM-1", "--outcome", "shipped", "--where", "src/a.cs",
                "--write")));

        var show = await AghubExeAsync(hub.PipeName, "show", "DM-1");
        Assert.Contains("title: Größe\n", show.Out);
        Assert.Contains("status: done\n", show.Out);
        Assert.Contains("closed_reason: shipped\n", show.Out);
        Assert.Contains(",e2e-session,\"hello, world\"\n", show.Out);
        Assert.Contains(",e2e-session,\"where: src/a.cs\"\n", show.Out);
        var log = await hub.LogAsync();
        Assert.NotEmpty(log.Skip(seeded));
        Assert.All(log.Skip(seeded),
            row => Assert.Equal(("e2e-session", "default", "e2e-agent"), (row.Session, row.Account, row.Agent)));
    }

    [Fact]
    public async Task BareNumber_ResolvesToCwdProject()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        await AghubAsync(hub.PipeName, "add", "--title", "a");

        var show = await AghubAsync(hub.PipeName, "show", "1");

        Assert.Equal(0, show.Exit);
        Assert.Contains("id: DM-1\n", show.Out);
    }
}
