using System.Globalization;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The fictional fixtures hold 14 backlog rows and 2 open threads.</summary>
public sealed class ImportTests : ImportTestBase
{
    [Fact]
    public async Task Import_ThenVerify_Exit0()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();

        var import = await ImportAsync(hub);

        Assert.True(import.Exit == 0, import.Out + import.Error);
        Assert.Contains($"  created: {SourceRows}\n  already_present: 0\n", import.Out);
        var verify = await VerifyAsync(hub);
        Assert.True(verify.Exit == 0, verify.Out + verify.Error);
        Assert.Contains("mismatches[0]{externalId,field,source,hub}:\n", verify.Out);
        Assert.Contains("  waiting,1,1\n", verify.Out);
        var links = (await hub.Client.ShowAsync(
                new ShowRequest { Envelope = TestHub.Owner, Refs = { "DM-11", "DM-13" } },
                cancellationToken: TestContext.Current.CancellationToken)).Items
            .SelectMany(i => i.Links).Select(l => (l.From, l.Type, l.To));
        Assert.Equal([("DM-11", "duplicates", "DM-5"), ("DM-13", "related", "DM-7")], links);
    }

    [Fact]
    public async Task ImportTwice_SecondIsAllAlreadyPresent()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        Assert.Equal(0, (await ImportAsync(hub)).Exit);
        var logged = (await hub.LogAsync()).Count;

        var second = await ImportAsync(hub);

        Assert.True(second.Exit == 0, second.Out + second.Error);
        Assert.Contains($"  created: 0\n  already_present: {SourceRows}\n", second.Out);
        Assert.Equal(logged, (await hub.LogAsync()).Count);
    }

    [Fact]
    public async Task Verify_FailsOnTamperedField()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        Assert.Equal(0, (await ImportAsync(hub)).Exit);
        var rev = (await hub.Client.ShowAsync(new ShowRequest { Envelope = TestHub.Owner, Refs = { "DM-7" } },
            cancellationToken: TestContext.Current.CancellationToken)).Items[0].Task.Revision;
        Assert.Equal(0,
            (await AghubAsync(hub.PipeName, "update", "DM-7", "--rev", rev.ToString(), "--title", "changed")).Exit);
        Assert.Equal(0, (await AghubAsync(hub.PipeName, "note", "DM-1", "--text", "added later")).Exit);

        var verify = await VerifyAsync(hub);

        Assert.True(verify.Exit == 1, verify.Out + verify.Error);
        Assert.True(verify.Out.Contains("mismatches[2]{externalId,field,source,hub}:\n") &&
                    verify.Out.Contains("\n  \"7\",title,First twin.,changed\n")
                    && verify.Out.Contains("\n  \"1\",notes,"), verify.Out);
    }

    [Fact]
    public async Task RemovedLink_FailsVerify_AndMakesReimportAConflict()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        Assert.Equal(0, (await ImportAsync(hub)).Exit);
        var link = (await hub.Client.ShowAsync(new ShowRequest { Envelope = TestHub.Owner, Refs = { "DM-11" } },
                cancellationToken: TestContext.Current.CancellationToken))
            .Items[0].Links.Single(l => l.Type == "duplicates");
        Assert.Equal(0,
            (await AghubAsync(hub.PipeName, "link", "--remove", link.Id.ToString(CultureInfo.InvariantCulture))).Exit);
        var logged = (await hub.LogAsync()).Count;

        var verify = await VerifyAsync(hub);
        var import = await ImportAsync(hub);

        Assert.True(verify.Exit == 1, verify.Out + verify.Error);
        Assert.True(
            verify.Out.Contains("mismatches[1]{externalId,field,source,hub}:\n") &&
            verify.Out.Contains(",links,duplicates DM-5,\"\"\n"), verify.Out);
        Assert.True(import.Exit == 1, import.Out + import.Error);
        Assert.Contains("with another links", import.Out);
        Assert.Equal(logged, (await hub.LogAsync()).Count);
    }

    [Fact]
    public async Task AddedLink_FailsVerify()
    {
        await using var hub = await TestHub.StartAsync();
        await hub.SeedAsync();
        Assert.Equal(0, (await ImportAsync(hub)).Exit);
        Assert.Equal(0, (await AghubAsync(hub.PipeName, "link", "DM-1", "related", "DM-2")).Exit);

        var verify = await VerifyAsync(hub);

        Assert.True(verify.Exit == 1, verify.Out + verify.Error);
        Assert.True(
            verify.Out.Contains("mismatches[1]{externalId,field,source,hub}:\n") &&
            verify.Out.Contains(",links,\"\",related DM-2\n"), verify.Out);
    }
}
