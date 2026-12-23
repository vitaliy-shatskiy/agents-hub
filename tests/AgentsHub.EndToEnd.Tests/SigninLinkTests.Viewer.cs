using System.Net;
using AgentsHub.Site;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

public sealed partial class SigninLinkTests
{
    private const string ViewerFields = "{ viewer { name readOnlyUntil agent agentSession linkMadeAt linkMadeBy } }";

    // the read-only session's viewer names who minted the link and when; the owner's own session has none of it
    [Fact]
    public async Task Viewer_LinkProvenance_ForTheAgentOnly()
    {
        Assert.SkipUnless(EnrollTests.Elevated(),
            "the owner is an elevated session of the hub's user (D65): run the tests elevated");
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        using var owner = await SiteSession.SignInAsync(dev);
        using var channel = TestHub.Channel(dev.PipeName);
        var client = new HubMemory.HubMemoryClient(channel);
        var made = dev.Time.GetUtcNow();
        var envelope = new Envelope
        {
            Agent = "planner", Session = "b2e6f013-1111-2222-3333-444455556666", Account = "personal",
            Cwd = TestHub.Owner.Cwd
        };
        var minted = await client.SiteSigninLinkAsync(new SiteSigninLinkRequest { Envelope = envelope, Minutes = 60 },
            cancellationToken: Ct);
        dev.Time.Advance(TimeSpan
            .FromMinutes(3)); // redeemed later than minted: "made" is the mint's instant, not the redeem's

        using var agent = dev.TcpClient(new CookieContainer());
        using (var redeemed = await agent.GetAsync(Redeem(minted.Token), Ct))
        {
            Assert.Equal(HttpStatusCode.Redirect, redeemed.StatusCode);
        }

        var viewer = (await TextAsync(dev, agent, ViewerFields)).Body?["data"]?["viewer"];
        Assert.Equal("planner", viewer?["agent"]?.GetValue<string>());
        Assert.Equal("b2e6f013-1111-2222-3333-444455556666", viewer?["agentSession"]?.GetValue<string>());
        Assert.Equal("owner", viewer?["linkMadeBy"]?.GetValue<string>());
        Assert.Equal(made, viewer!["linkMadeAt"]!.GetValue<DateTimeOffset>(), TimeSpan.FromSeconds(1));
        Assert.Equal(made + TimeSpan.FromMinutes(60), viewer["readOnlyUntil"]!.GetValue<DateTimeOffset>(),
            TimeSpan.FromSeconds(1));

        var mine = (await owner.QueryAsync(ViewerFields))?["data"]?["viewer"];
        Assert.Equal("owner", mine?["name"]?.GetValue<string>()); // positive control: the owner's viewer is there
        foreach (var field in new[] { "readOnlyUntil", "agent", "agentSession", "linkMadeAt", "linkMadeBy" })
            Assert.Null(mine?[field]);
    }

    // a link minted by a caller with no agent and no session still says when and by whom
    [Fact]
    public async Task Viewer_LinkWithoutAgent_SaysWhenAndByWhom()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        var made = dev.Time.GetUtcNow();
        var service = dev.App.Services.GetRequiredService<ISiteService>();
        await service.EnsureUserAsync(ChangeContext.Owner, Ct);
        var token = (await service.IssueSigninLinkAsync(30, null, new ChangeContext(null, null, null, "owner", null),
            Ct)).Token;
        using var agent = dev.TcpClient(new CookieContainer());
        using (var redeemed = await agent.GetAsync(Redeem(token), Ct))
        {
            Assert.Equal(HttpStatusCode.Redirect, redeemed.StatusCode);
        }

        var viewer = (await TextAsync(dev, agent, ViewerFields)).Body?["data"]?["viewer"];
        Assert.Null(viewer?["agent"]);
        Assert.Null(viewer?["agentSession"]);
        Assert.Equal("owner", viewer?["linkMadeBy"]?.GetValue<string>());
        Assert.Equal(made, viewer!["linkMadeAt"]!.GetValue<DateTimeOffset>(), TimeSpan.FromSeconds(1));
    }
}
