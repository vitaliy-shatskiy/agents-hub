using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using AgentsHub.Core;

namespace AgentsHub.EndToEnd.Tests;

public sealed partial class SigninLinkTests
{
    // a Location header is ASCII: a next the redirect cannot carry is refused before the link is spent
    [Theory]
    [InlineData("/tasks/é")]
    [InlineData("/tasks?q=中")]
    [InlineData("/tasks\u007f")]
    public async Task Redeem_NextNotPrintableAscii_Refused_LinkStaysLive(string next)
    {
        var token = await IssueAsync(hub);
        using var http = hub.TcpClient(new CookieContainer());
        using var refused = await http.GetAsync(Redeem(token, next), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.False(refused.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await hub.GraphqlAsync(http, Persisted(LiveHubFixture.ViewerQueryId))).Status);

        using var inside = await http.GetAsync(Redeem(token, "/tasks"), Ct);
        Assert.Equal(HttpStatusCode.Redirect, inside.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await hub.GraphqlAsync(http, Persisted(LiveHubFixture.ViewerQueryId))).Status);
    }

    // the token is checked before the asker: only a live link tells the owner's browser apart, and stays unused
    [Fact]
    public async Task Redeem_TokenCheckedBeforeTheAsker_SameAnswerWhoeverAsks()
    {
        await using var site = await LiveHubFixture.StartAsync();
        using var owner = await SiteSession.SignInAsync(site);
        var (agent, _) = await ReadOnlyAsync(site);
        using var disposeAgent = agent;
        using var nobody = site.TcpClient(new CookieContainer());
        var spent = await IssueAsync(site);
        using (var other = site.TcpClient(new CookieContainer()))
        using (var redeemed = await other.GetAsync(Redeem(spent), Ct))
        {
            Assert.Equal(HttpStatusCode.Redirect, redeemed.StatusCode);
        }

        Uri[] dead =
        [
            new(ReadOnlySession.RedeemPath, UriKind.Relative),
            Redeem(Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32))), Redeem("not-a-token"),
            Redeem(spent)
        ];
        foreach (var link in dead)
        {
            var answers = new List<string>();
            foreach (var asker in (HttpClient[])[nobody, owner.Http, agent])
            {
                using var response = await asker.GetAsync(link, Ct);
                Assert.False(response.Headers.Contains("Set-Cookie"));
                answers.Add($"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
            }

            Assert.StartsWith("410 ", answers[0], StringComparison.Ordinal);
            Assert.All(answers, answer => Assert.Equal(answers[0], answer));
        }

        // the positive control of the owner rule: a live link in the owner's browser is 409, and stays for the agent's
        var live = await IssueAsync(site);
        using var conflict = await owner.Http.GetAsync(Redeem(live), Ct);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        using var mine = await nobody.GetAsync(Redeem(live), Ct);
        Assert.Equal(HttpStatusCode.Redirect, mine.StatusCode);
    }

    // many browsers redeem one link at once, each past the live check before the first redeem lands: one is signed in
    [Fact]
    public async Task Redeem_TwentyFourAtOnce_OneSession_NoCookieForALoser()
    {
        const int Browsers = 24;
        RedeemBarrier? barrier = null;
        await using var site =
            await LiveHubFixture.StartAsync(configure: b => barrier = RedeemBarrier.Replace(b.Services, Browsers));
        var token = await IssueAsync(site);
        var browsers = Enumerable.Range(0, Browsers).Select(_ => new CookieContainer()).ToList();
        var clients = browsers.Select(site.TcpClient).ToList();
        var answers = new List<HttpResponseMessage>();
        try
        {
            answers.AddRange(await Task.WhenAll(clients.Select(c => c.GetAsync(Redeem(token), Ct))));
            Assert.Equal(Browsers,
                barrier!.Arrived); // every request reached the write with its cookie already in the response
            Assert.Single(answers, a => a.StatusCode == HttpStatusCode.Redirect);
            Assert.Equal(Browsers - 1, answers.Count(a => a.StatusCode == HttpStatusCode.Gone));
            var signedIn = 0;
            for (var i = 0; i < Browsers; i++)
            {
                var won = answers[i].StatusCode == HttpStatusCode.Redirect;
                Assert.Equal(won, answers[i].Headers.Contains("Set-Cookie"));
                Assert.Equal(won ? 1 : 0, browsers[i].Count);
                var status = (await site.GraphqlAsync(clients[i], Persisted(LiveHubFixture.ViewerQueryId))).Status;
                Assert.Equal(won ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, status);
                signedIn += won ? 1 : 0;
            }

            Assert.Equal(1, signedIn);
            Assert.Equal(1L, site.Scalar("SELECT count(*) FROM site_SigninLink WHERE Session IS NOT NULL"));
        }
        finally
        {
            foreach (var answer in answers)
                answer.Dispose();
            foreach (var client in clients)
                client.Dispose();
        }
    }
}
