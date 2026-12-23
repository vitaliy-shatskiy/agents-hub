using AgentsHub.Site;
using AgentsHub.Storage;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

public sealed partial class SigninLinkTests
{
    // over the pipe a lifetime out of 1-480 is refused and no link row appears
    [Theory]
    [InlineData(481)]
    [InlineData(-1)]
    public async Task SigninLink_OverThePipe_MinutesOutOfRange_Refused_NoRow(int minutes)
    {
        Assert.SkipUnless(EnrollTests.Elevated(),
            "the owner is an elevated session of the hub's user (D65): run the tests elevated");
        await hub.App.Services.GetRequiredService<ISiteService>().EnsureUserAsync(ChangeContext.Owner, Ct);
        using var channel = TestHub.Channel(hub.PipeName);
        var client = new HubMemory.HubMemoryClient(channel);
        var before = hub.Scalar(Links);

        await Assert.ThrowsAsync<RpcException>(async () =>
            await client.SiteSigninLinkAsync(new SiteSigninLinkRequest { Envelope = TestHub.Owner, Minutes = minutes },
                cancellationToken: Ct));

        Assert.Equal(before, hub.Scalar(Links));
        // positive control: the same caller mints at the cap
        var minted =
            await client.SiteSigninLinkAsync(new SiteSigninLinkRequest { Envelope = TestHub.Owner, Minutes = 480 },
                cancellationToken: Ct);
        Assert.Equal(480, minted.Minutes);
        Assert.Equal(before + 1, hub.Scalar(Links));
    }
}
