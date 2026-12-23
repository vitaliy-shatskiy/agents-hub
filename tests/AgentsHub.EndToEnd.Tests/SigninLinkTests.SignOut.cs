using System.Net;
using System.Text.Json.Nodes;

namespace AgentsHub.EndToEnd.Tests;

public sealed partial class SigninLinkTests
{
    // the agent's sign-out ends the session at the hub: a copied cookie is refused and its open socket ends
    [Fact]
    public async Task ReadOnly_SignOut_EndsTheSessionForACopiedCookieToo()
    {
        await using var site = await LiveHubFixture.StartAsync();
        using var owner = await SiteSession.SignInAsync(site);
        var (agent, cookies) = await ReadOnlyAsync(site);
        using (agent)
        {
            var copied = site.Copy(cookies);
            using var copy = site.TcpClient(copied);
            Assert.Equal(HttpStatusCode.OK,
                (await site.GraphqlAsync(copy, Persisted(LiveHubFixture.ViewerQueryId))).Status); // positive control
            var (open, handshake) = await site.WebSocketAsync(copied);
            Assert.True(open is not null, $"handshake {handshake}");
            using (open)
            {
                await SendAsync(open, new JsonObject { ["type"] = "connection_init", ["payload"] = new JsonObject() });
                Assert.Equal("connection_ack", (await NextAsync(open))["type"]?.GetValue<string>());

                using var signOut = site.Post("/auth/signout", "{}");
                Assert.Equal(HttpStatusCode.NoContent, (await agent.SendAsync(signOut, Ct)).StatusCode);

                Assert.Equal(HttpStatusCode.Unauthorized,
                    (await site.GraphqlAsync(copy, Persisted(LiveHubFixture.ViewerQueryId))).Status);
                var (late, status) = await site.WebSocketAsync(copied);
                late?.Dispose();
                Assert.Equal(HttpStatusCode.Unauthorized, status);
                Assert.True(await EndedAsync(open, long.MaxValue),
                    "the socket of the copied cookie outlived the sign-out");
                Assert.Equal(1L,
                    site.Scalar(
                        "SELECT count(*) FROM site_SigninLink WHERE EndedAt IS NOT NULL AND Session LIKE 'agent-%'"));
                // the owner's session is untouched
                Assert.Equal(HttpStatusCode.OK,
                    (await site.GraphqlAsync(owner.Http, Persisted(LiveHubFixture.ViewerQueryId))).Status);
            }
        }
    }
}
