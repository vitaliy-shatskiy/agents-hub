namespace AgentsHub.EndToEnd.Tests;

/// <summary>Imports that write nothing, and what the next capsule says of an import.</summary>
public sealed class ImportConflictTests : ImportTestBase
{
    [Fact]
    public async Task Conflict_WritesNothing()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        for (var i = 1; i <= 7; i++)
            await hub.Client.AddAsync(new AddRequest { Envelope = TestHub.Owner, Title = $"native {i}" },
                cancellationToken: TestContext.Current.CancellationToken);
        var logged = (await hub.LogAsync()).Count;

        var import = await ImportAsync(hub);

        Assert.True(import.Exit == 1, import.Out + import.Error);
        Assert.Contains("number 7 is taken by DM-7", import.Out);
        Assert.Equal(7, (await TasksAsync(hub)).Count);
        Assert.Equal(logged, (await hub.LogAsync()).Count);
    }

    [Fact]
    public async Task DryRun_WritesNothing()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        var logged = (await hub.LogAsync()).Count;

        var dry = await ImportAsync(hub, "--dry-run");

        Assert.True(dry.Exit == 0, dry.Out + dry.Error);
        Assert.Contains($"  dry_run: true\n  created: {SourceRows}\n", dry.Out);
        Assert.Empty(await TasksAsync(hub));
        Assert.Equal(logged, (await hub.LogAsync()).Count);
    }

    [Fact]
    public async Task Import_IsHistory_TheNextCapsuleHasNoChangedSection()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();

        var import = await ImportAsync(hub);

        Assert.True(import.Exit == 0, import.Out + import.Error);
        var capsule = await CapsuleAsync(hub);
        Assert.Contains("ready[", capsule); // the imported tasks are there, only not as news
        Assert.DoesNotContain("changed[", capsule);
        // what happens after the import is news again
        Assert.Equal(0, (await AghubAsync(hub.PipeName, "add", "--title", "after the import")).Exit);
        Assert.Matches(@"changed\[1\]\{[^\n]*\n  DM-17,", await CapsuleAsync(hub));
    }

    [Fact]
    public async Task Import_KeepChanges_TheNextCapsuleShowsThem()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();

        var import = await ImportAsync(hub, "--keep-changes");

        Assert.True(import.Exit == 0, import.Out + import.Error);
        Assert.Contains("changed[", await CapsuleAsync(hub));
    }
}
