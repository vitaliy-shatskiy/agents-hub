using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using HotChocolate.Execution;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Nothing of a read-only session works past its end.</summary>
public sealed partial class SigninLinkTests
{
    /// <summary>One document per subscription field; a field added without one fails the test.</summary>
    private static Dictionary<string, string> Streams(long from)
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["changes"] = $"subscription {{ changes(afterSeq: {from}) {{ seq }} }}",
            ["directorySwitch"] =
                $"subscription {{ directorySwitch(id: \"{Convert.ToBase64String(Encoding.UTF8.GetBytes("MemoryDirectory:1"))}\") {{ __typename }} }}"
        };
    }

    [Fact]
    public async Task ReadOnly_EverySubscriptionOfTheSchema_EndsWithTheSession()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        var ubt = await SeededAsync(dev);
        var (agent, cookies) = await ReadOnlyAsync(dev, 10);
        using (agent)
        {
            dev.Time.Advance(TimeSpan.FromMinutes(9));
            Assert.Equal(HttpStatusCode.OK, (await TextAsync(dev, agent, "{ viewer { name } }")).Status);
            var executor = await dev.App.Services.GetRequiredService<IRequestExecutorProvider>()
                .GetExecutorAsync(cancellationToken: Ct);
            var streams = Streams(dev.Scalar("SELECT max(Seq) FROM log_Change"));
            Assert.Equal(
                executor.Schema.SubscriptionType!.Fields.Where(f => !f.IsIntrospectionField).Select(f => f.Name)
                    .Order(StringComparer.Ordinal),
                streams.Keys.Order(StringComparer.Ordinal));
            var sockets = new Dictionary<string, ClientWebSocket>(StringComparer.Ordinal);
            try
            {
                foreach (var (name, document) in streams)
                {
                    var (socket, handshake) = await dev.WebSocketAsync(cookies);
                    Assert.True(socket is not null, $"{name}: handshake {handshake}");
                    sockets[name] = socket;
                    await SendAsync(socket,
                        new JsonObject { ["type"] = "connection_init", ["payload"] = new JsonObject() });
                    Assert.Equal("connection_ack", (await NextAsync(socket))["type"]?.GetValue<string>());
                    await SubscribeAsync(socket, "1", document);
                }

                // positive control: the stream is live before the end
                await ubt.CreateTaskAsync(new NewTask("DM", "before the end"), ChangeContext.Owner, Ct);
                Assert.Equal("next", (await NextAsync(sockets["changes"]))["type"]?.GetValue<string>());
                var mark = dev.Scalar("SELECT max(Seq) FROM log_Change");

                dev.Time.Advance(TimeSpan.FromMinutes(2));
                Assert.Equal(HttpStatusCode.Unauthorized, (await TextAsync(dev, agent, "{ viewer { name } }")).Status);
                await ubt.CreateTaskAsync(new NewTask("DM", "after the end"), ChangeContext.Owner, Ct);
                foreach (var (name, socket) in sockets)
                    Assert.True(await EndedAsync(socket, mark), $"{name} still delivers after the session's end");
            }
            finally
            {
                foreach (var socket in sockets.Values)
                    socket.Dispose();
            }
        }
    }

    [Fact]
    public async Task ReadOnly_CookieNeverOutlivesTheSession()
    {
        await using var site = await LiveHubFixture.StartAsync();
        var end = site.Time.GetUtcNow() + TimeSpan.FromMinutes(10);
        var (agent, cookies) = await ReadOnlyAsync(site, 10);
        using (agent)
        {
            Assert.Equal(end, Ticket(site, cookies).Properties.ExpiresUtc!.Value, TimeSpan.FromSeconds(1));
            site.Time.Advance(TimeSpan.FromMinutes(9));
            Assert.Equal(HttpStatusCode.OK,
                (await site.GraphqlAsync(agent, Persisted(LiveHubFixture.ViewerQueryId))).Status);
            var ticket = Ticket(site, cookies);
            Assert.True(ticket.Properties.ExpiresUtc <= end + TimeSpan.FromSeconds(1),
                $"the cookie now ends {ticket.Properties.ExpiresUtc:O}, the session {end:O}");
            Assert.False(ticket.Properties.AllowRefresh ?? true);
        }
    }

    // the owner's sign-out ends an agent session on its next request: the gate reads the security stamp itself, without
    // waiting for the cookie's stamp check
    [Fact]
    public async Task ReadOnly_OwnersSignOut_RefusesTheAgentsNextRequest_WithNoMinuteToWait()
    {
        await using var site = await LiveHubFixture.StartAsync();
        using var owner = await SiteSession.SignInAsync(site);
        var (agent, cookies) = await ReadOnlyAsync(site);
        using (agent)
        {
            Assert.Equal(HttpStatusCode.OK,
                (await site.GraphqlAsync(agent, Persisted(LiveHubFixture.ViewerQueryId))).Status); // positive control
            using var signOut = site.Post("/auth/signout", "{}");
            Assert.Equal(HttpStatusCode.NoContent, (await owner.Http.SendAsync(signOut, Ct)).StatusCode);

            Assert.Equal(HttpStatusCode.Unauthorized,
                (await site.GraphqlAsync(agent, Persisted(LiveHubFixture.ViewerQueryId))).Status);
            var (socket, handshake) = await site.WebSocketAsync(cookies);
            socket?.Dispose();
            Assert.Equal(HttpStatusCode.Unauthorized, handshake);
        }
    }

    /// <summary>Read with the hub's own keys.</summary>
    private static AuthenticationTicket Ticket(LiveHubFixture site, CookieContainer cookies)
    {
        var options = site.App.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);
        var cookie = cookies.GetCookies(new Uri(site.Origin))[options.Cookie.Name!] ??
                     throw new InvalidOperationException("no sign-in cookie");
        return options.TicketDataFormat.Unprotect(Uri.UnescapeDataString(cookie.Value)) ??
               throw new InvalidOperationException("the cookie is no ticket");
    }

    /// <summary>True when the hub ended the socket with nothing newer than <paramref name="mark" /> delivered.</summary>
    private static async Task<bool> EndedAsync(ClientWebSocket socket, long mark)
    {
        try
        {
            while (true)
            {
                var message = await NextAsync(socket);
                if (!string.Equals(message["type"]?.GetValue<string>(), "next", StringComparison.Ordinal))
                    continue;
                if (message["payload"]?["data"]?["changes"]?["seq"]?.GetValue<long>() is not { } seq || seq > mark)
                    return false;
            }
        }
        catch (Exception ex) when (ex is WebSocketException or JsonException or InvalidOperationException)
        {
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
