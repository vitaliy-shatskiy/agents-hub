using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentsHub.TestSupport;

/// <summary>
///     A signed-in browser of a <see cref="LiveHubFixture" />: a new passkey enrolled through a fresh link (which signs
///     in), its
///     cookies, and GraphQL posts with the site header and origin.
/// </summary>
public sealed class SiteSession : IDisposable
{
    private readonly LiveHubFixture _hub;

    private SiteSession(LiveHubFixture hub, HttpClient http, SoftPasskey passkey, CookieContainer cookies)
    {
        _hub = hub;
        Http = http;
        Passkey = passkey;
        Cookies = cookies;
    }

    public HttpClient Http { get; }

    public CookieContainer Cookies { get; }

    public SoftPasskey Passkey { get; }

    public void Dispose()
    {
        Http.Dispose();
        Passkey.Dispose();
    }

    /// <exception cref="InvalidOperationException">The enrolment did not answer 204.</exception>
    public static async Task<SiteSession> SignInAsync(LiveHubFixture hub)
    {
        ArgumentNullException.ThrowIfNull(hub);
        var cookies = new CookieContainer();
        var http = hub.TcpClient(cookies);
        var passkey = new SoftPasskey();
        var status = await hub.EnrollAsync(http, passkey);
        if (status != HttpStatusCode.NoContent)
        {
            http.Dispose();
            passkey.Dispose();
            throw new InvalidOperationException($"enrolment answered {status}");
        }

        return new SiteSession(hub, http, passkey, cookies);
    }

    public async Task<JsonNode?> QueryAsync(string query, object? variables = null)
    {
        return (await SendAsync(query, variables)).Body;
    }

    public async Task<(HttpStatusCode Status, JsonNode? Body)> SendAsync(string query, object? variables = null,
        bool siteHeader = true)
    {
        var body = JsonSerializer.Serialize(new { query, variables });
        using var request = _hub.Post("/graphql", body, siteHeader);
        using var response = await Http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length > 0 && text[0] == '{' ? JsonNode.Parse(text) : null);
    }
}