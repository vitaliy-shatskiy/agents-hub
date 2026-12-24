namespace AgentsHub.EndToEnd.Tests;

/// <summary>The capsule mark around conflicts, dry runs, repeats and replayed imports.</summary>
public sealed class ImportCapsuleTests : ImportTestBase
{
    [Fact]
    public async Task Conflict_LeavesTheCapsuleMarkAlone()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        for (var i = 1; i <= 7; i++)
            await hub.Client.AddAsync(new AddRequest { Envelope = TestHub.Owner, Title = $"native {i}" },
                cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(1, (await ImportAsync(hub)).Exit);

        Assert.Contains("changed[7]", await CapsuleAsync(hub));
    }

    [Fact]
    public async Task DryRun_AndARepeatThatCreatesNothing_LeaveTheCapsuleMarkAlone()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        Assert.Equal(0, (await ImportAsync(hub, "--keep-changes")).Exit);

        Assert.Equal(0, (await ImportAsync(hub, "--dry-run")).Exit);
        Assert.Contains("changed[", await CapsuleAsync(hub));

        Assert.Equal(0, (await ImportAsync(hub)).Exit);
        Assert.Contains("changed[", await CapsuleAsync(hub));
    }

    [Fact]
    public async Task Reimport_AfterAnAddedTask_TheTaskStaysNews()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        Assert.Equal(0, (await ImportAsync(hub)).Exit);
        Assert.Equal(0, (await AghubAsync(hub.PipeName, "add", "--title", "after the import")).Exit);

        var again = await ImportAsync(hub);

        Assert.True(again.Exit == 0, again.Out + again.Error);
        Assert.Contains($"  created: 0\n  already_present: {SourceRows}\n", again.Out);
        Assert.Matches(@"changed\[1\]\{[^\n]*\n  DM-17,", await CapsuleAsync(hub));
    }

    [Fact]
    public async Task ImportReplayedWithItsKey_AfterAnAddedTask_TheTaskStaysNews()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        var envelope = TestHub.Owner;
        envelope.IdempotencyKey = Guid.NewGuid().ToString();
        var request = new ImportRequest { Envelope = envelope, ProjectKey = "DM" };
        request.Rows.Add(new ImportTask
        {
            Number = 1, ExternalSystem = "backlog", ExternalId = "1", Type = "Task", Status = "open", Title = "imported"
        });
        Assert.Equal(1, (await hub.Client.ImportAsync(request, cancellationToken: ct)).Created);
        await hub.Client.AddAsync(new AddRequest { Envelope = TestHub.Owner, Title = "after the import" },
            cancellationToken: ct);

        // a client that lost the reply calls again: the stored result, and the mark of that import
        Assert.Equal(1, (await hub.Client.ImportAsync(request, cancellationToken: ct)).Created);

        Assert.Matches(@"changed\[1\]\{[^\n]*\n  DM-2,", await CapsuleAsync(hub));
    }
}
