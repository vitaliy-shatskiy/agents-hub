using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Identity;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Shared by the PasskeyApi test classes.</summary>
internal static class PasskeyApiKit
{
    internal const string ListQuery =
        "{ passkeys { hostnames items { id credentialId name hostname createdAt lastUsedAt thisSession removable } } }";

    internal const string RemoveMutation =
        "mutation($id: ID!, $grant: String!) { removePasskey(id: $id, grant: $grant) { name hostname thisSession } }";

    internal static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static Task<LiveHubFixture> StartAsync()
    {
        return LiveHubFixture.StartAsync(environment: "Development");
    }

    internal static async Task<Client> EnrolledAsync(LiveHubFixture hub)
    {
        var client = new Client(hub);
        try
        {
            Assert.Equal(HttpStatusCode.NoContent, await hub.EnrollAsync(client.Http, client.Passkey));
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    internal static async Task<string> StepUpAsync(LiveHubFixture hub, Client client, string action, string subject)
    {
        var target = $"\"action\":{JsonSerializer.Serialize(action)},\"subject\":{JsonSerializer.Serialize(subject)}";
        using var ask = hub.Post("/auth/stepup/options", $"{{{target}}}");
        using var options = await client.Http.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.OK, options.StatusCode);
        var assertion = client.Passkey.CreateAssertion(await options.Content.ReadAsStringAsync(Ct), hub.Origin);
        using var complete = hub.Post("/auth/stepup/complete", $"{{{target},\"credential\":{assertion}}}");
        using var done = await client.Http.SendAsync(complete, Ct);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        return JsonNode.Parse(await done.Content.ReadAsStringAsync(Ct))?["grant"]?.GetValue<string>() ??
               throw new InvalidOperationException("no grant");
    }

    internal static async Task<string> AddOptionsAsync(LiveHubFixture hub, Client client)
    {
        var grant = await StepUpAsync(hub, client, "add-passkey", "new");
        using var ask = hub.Post("/auth/passkeys/options", $"{{\"grant\":\"{grant}\"}}");
        using var options = await client.Http.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.OK, options.StatusCode);
        return await options.Content.ReadAsStringAsync(Ct);
    }

    internal static async Task<JsonNode> ListAsync(LiveHubFixture hub, Client client)
    {
        var (status, body) = await hub.GraphqlAsync(client.Http, Json(ListQuery, null));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Null(body?["errors"]);
        return body?["data"]?["passkeys"] ?? throw new InvalidOperationException("no passkeys");
    }

    internal static async Task<string> NodeIdAsync(LiveHubFixture hub, Client client, SoftPasskey passkey)
    {
        return Items(await ListAsync(hub, client))
            .Single(p => p["credentialId"]!.GetValue<string>() == Id(passkey))["id"]!.GetValue<string>();
    }

    internal static Task<(HttpStatusCode Status, JsonNode? Body)> RemoveAsync(LiveHubFixture hub, Client client,
        string id, string grant)
    {
        return hub.GraphqlAsync(client.Http, Json(RemoveMutation, new JsonObject { ["id"] = id, ["grant"] = grant }));
    }

    internal static async Task<string?> RemoveErrorAsync(LiveHubFixture hub, Client client, string id, string grant)
    {
        var (_, body) = await RemoveAsync(hub, client, id, grant);
        Assert.Null(body?["data"]?["removePasskey"]);
        return body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>();
    }

    internal static async Task<HttpStatusCode> StatusAsync(HttpClient http, HttpRequestMessage request)
    {
        using (request)
        {
            using var response = await http.SendAsync(request, Ct);
            return response.StatusCode;
        }
    }

    internal static string Json(string query, JsonObject? variables)
    {
        return new JsonObject { ["query"] = query, ["variables"] = variables ?? new JsonObject() }.ToJsonString();
    }

    internal static IReadOnlyList<JsonNode> Items(JsonNode list)
    {
        return [.. list["items"]!.AsArray().Select(p => p!)];
    }

    internal static JsonNode Single(JsonNode list)
    {
        return Assert.Single(Items(list));
    }

    internal static string Id(SoftPasskey passkey)
    {
        return Base64Url.EncodeToString(passkey.CredentialId);
    }

    internal static UserPasskeyInfo OtherHostPasskey()
    {
        return new UserPasskeyInfo(RandomNumberGenerator.GetBytes(16), [1, 2, 3], DateTimeOffset.UtcNow, 0,
            null, true, false, false, [], []);
    }

    internal sealed class Client(LiveHubFixture hub, SoftPasskey? passkey = null, CookieContainer? cookies = null)
        : IDisposable
    {
        private HttpClient? _http;
        public CookieContainer Cookies { get; } = cookies ?? new CookieContainer();
        public SoftPasskey Passkey { get; } = passkey ?? new SoftPasskey();
        public HttpClient Http => _http ??= hub.TcpClient(Cookies);

        public void Dispose()
        {
            _http?.Dispose();
            if (passkey is null)
                Passkey.Dispose();
        }
    }
}
