using System.Net;

namespace AgentsHub.EndToEnd.Tests;

public sealed partial class SigninLinkTests
{
    // a link opened in the browser that holds the owner's session would replace it with the read-only one
    [Fact]
    public async Task Redeem_InTheOwnersBrowser_Refused_LinkStaysLive_OwnerStays()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        using var owner = await SiteSession.SignInAsync(dev);
        var token = await IssueAsync(dev);

        using var refused = await owner.Http.GetAsync(Redeem(token), Ct);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("signed in as the owner", await refused.Content.ReadAsStringAsync(Ct),
            StringComparison.Ordinal);
        Assert.False(refused.Headers.Contains("Set-Cookie"));
        var viewer = (await owner.QueryAsync("{ viewer { name readOnlyUntil } }"))?["data"]?["viewer"];
        Assert.Equal("owner", viewer?["name"]?.GetValue<string>());
        Assert.Null(viewer?["readOnlyUntil"]);
        using var other = dev.TcpClient(new CookieContainer());
        using var redeemed = await other.GetAsync(Redeem(token), Ct);
        Assert.Equal(HttpStatusCode.Redirect, redeemed.StatusCode);
    }

    // a cross-site navigation reaches the hub without the owner's SameSite=Strict cookie, so the owner check cannot see the
    // owner and the redeem would replace that cookie: cross-site is refused and the link stays
    [Fact]
    public async Task Redeem_FollowedFromAnotherSite_Refused_LinkStaysLive()
    {
        var token = await IssueAsync(hub);
        using var http = hub.TcpClient(new CookieContainer());
        using var followed = new HttpRequestMessage(HttpMethod.Get, Redeem(token));
        followed.Headers.Add("Sec-Fetch-Site", "cross-site");

        using var refused = await http.SendAsync(followed, Ct);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("The link is still unused", await refused.Content.ReadAsStringAsync(Ct),
            StringComparison.Ordinal);
        Assert.False(refused.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await hub.GraphqlAsync(http, Persisted(LiveHubFixture.ViewerQueryId))).Status);
        // pasted into the address bar, the same link redeems
        using var pasted = new HttpRequestMessage(HttpMethod.Get, Redeem(token));
        pasted.Headers.Add("Sec-Fetch-Site", "none");
        using var redeemed = await http.SendAsync(pasted, Ct);
        Assert.Equal(HttpStatusCode.Redirect, redeemed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await hub.GraphqlAsync(http, Persisted(LiveHubFixture.ViewerQueryId))).Status);
    }

    // the link opened directly, by a non-browser client, same-origin or same-site: all redeem
    [Theory]
    [InlineData(null)]
    [InlineData("none")]
    [InlineData("same-origin")]
    [InlineData("same-site")]
    public async Task Redeem_NotFromAnotherSite_Redeems(string? fetchSite)
    {
        var token = await IssueAsync(hub);
        using var http = hub.TcpClient(new CookieContainer());
        using var request = new HttpRequestMessage(HttpMethod.Get, Redeem(token));
        if (fetchSite is not null)
            request.Headers.Add("Sec-Fetch-Site", fetchSite);
        using var redeemed = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Redirect, redeemed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await hub.GraphqlAsync(http, Persisted(LiveHubFixture.ViewerQueryId))).Status);
    }

    // passkey credential ids are the subjects of the owner's step-up: a read-only session has no use for them
    [Fact]
    public async Task ReadOnly_SeesNoPasskey()
    {
        const string Passkeys = "{ passkeys { hostnames items { id credentialId } } }";
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        using var owner = await SiteSession.SignInAsync(dev);
        var (agent, _) = await ReadOnlyAsync(dev);
        using (agent)
        {
            var mine = (await owner.QueryAsync(Passkeys))?["data"]?["passkeys"]?["items"]?[0];
            var (id, credential) = (mine?["id"]?.GetValue<string>(), mine?["credentialId"]?.GetValue<string>());
            Assert.NotNull(id);
            Assert.NotNull(credential);

            var (status, theirs) = await TextAsync(dev, agent, Passkeys);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Empty(theirs!["data"]!["passkeys"]!["items"]!.AsArray());
            Assert.Equal(0, theirs["data"]!["passkeys"]!["hostnames"]!.GetValue<int>());
            var node = (await TextAsync(dev, agent,
                $"{{ node(id: \"{id}\") {{ id ... on Passkey {{ credentialId }} }} }}")).Body;
            Assert.NotNull(node?["data"]);
            Assert.Null(node["data"]!["node"]);
            Assert.DoesNotContain(credential, node.ToJsonString(), StringComparison.Ordinal);
            // positive control: the owner's session resolves the same node
            Assert.NotNull((await owner.QueryAsync($"{{ node(id: \"{id}\") {{ id }} }}"))?["data"]?["node"]);
        }
    }
}
