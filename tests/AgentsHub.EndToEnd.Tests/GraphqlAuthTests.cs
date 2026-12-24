using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentsHub.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Who may ask the site's GraphQL endpoint, from where, with what.</summary>
public sealed class GraphqlAuthTests(LiveHubFixture hub) : IClassFixture<LiveHubFixture>, IDisposable
{
    private const string ViewerText = "{\"query\":\"{ viewer { name } }\"}";
    private const string Foreign = "http://localhost:5173";

    private readonly string _tmp = Directory
        .CreateDirectory(Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"))).FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Directory.Delete(_tmp, true);
    }

    [Fact]
    public async Task GraphQl_Anonymous_401()
    {
        using var http = hub.TcpClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await hub.GraphqlAsync(http, ViewerText)).Status);
    }

    [Fact]
    public async Task Anonymous_NoLoginRedirect()
    {
        using var http = hub.TcpClient();
        using var request = hub.Post("/graphql", ViewerText);
        using var response = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task Mutation_WithoutHeader_403()
    {
        var (http, _) = await SignedInAsync(hub);
        using (http)
        {
            using var request = hub.Post("/graphql", "{\"query\":\"mutation { signOut }\"}", false);
            using var response = await http.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            // still signed in
            var (status, body) = await hub.GraphqlAsync(http, Persisted(LiveHubFixture.ViewerQueryId));
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal("owner", body?["data"]?["viewer"]?["name"]?.GetValue<string>());
        }
    }

    [Fact]
    public async Task Query_SignedIn_ReturnsHubStatus()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        var (http, _) = await SignedInAsync(dev);
        using (http)
        {
            var (status, body) = await dev.GraphqlAsync(http,
                "{\"query\":\"{ hubStatus { version queue { waiting rejected } workers { name awake } eco { until } lastSeq } }\"}");
            Assert.Equal(HttpStatusCode.OK, status);
            // the newest Seq, so the shell subscribes from now (the enrolment wrote rows: not the empty log's 0)
            var newest = dev.Scalar("SELECT coalesce(max(Seq), 0) FROM log_Change");
            Assert.True(newest > 0);
            Assert.Equal(newest, body?["data"]?["hubStatus"]?["lastSeq"]?.GetValue<long>());
            var version = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
                .InformationalVersion;
            Assert.Equal(version, body?["data"]?["hubStatus"]?["version"]?.GetValue<string>());
            Assert.Null(body?["data"]?["hubStatus"]?["eco"]);
        }
    }

    [Fact]
    public async Task ForeignOrigin_Refused()
    {
        var (http, _) = await SignedInAsync(hub);
        using (http)
        {
            using var graphql = hub.Post("/graphql", Persisted(LiveHubFixture.ViewerQueryId), origin: Foreign);
            Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(graphql, Ct)).StatusCode);
            using var signOut = hub.Post("/auth/signout", "{}", origin: Foreign);
            Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(signOut, Ct)).StatusCode);
            // positive control: the site's own origin, and still signed in
            Assert.Equal(HttpStatusCode.OK,
                (await hub.GraphqlAsync(http, Persisted(LiveHubFixture.ViewerQueryId))).Status);
        }
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/assets/a.js")]
    [InlineData("/tasks")]
    public async Task Index_FrameAncestorsNone(string path)
    {
        using var http = hub.TcpClient();
        using var response = await http.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("frame-ancestors 'none'",
            string.Join(";", response.Headers.GetValues("Content-Security-Policy")), StringComparison.Ordinal);
        Assert.Contains("default-src 'self'", string.Join(";", response.Headers.GetValues("Content-Security-Policy")),
            StringComparison.Ordinal);
        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
    }

    [Fact]
    public async Task Page_OnIpHost_RedirectsToLocalhost()
    {
        using var http = hub.TcpClient();
        using var page = await http.GetAsync(new Uri($"http://127.0.0.1:{hub.SitePort}/tasks?x=1"), Ct);
        Assert.Equal(HttpStatusCode.PermanentRedirect, page.StatusCode);
        Assert.Equal(new Uri($"{hub.Origin}/tasks?x=1"), page.Headers.Location);
        // the API is not redirected (clients post to 127.0.0.1)
        using var request = hub.Post($"http://127.0.0.1:{hub.SitePort}/graphql", ViewerText);
        using var api = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, api.StatusCode);
        using var health = await http.GetAsync(new Uri($"http://127.0.0.1:{hub.SitePort}/healthz"), Ct);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    [Fact]
    public async Task PersistedOperation_UnknownId_Refused()
    {
        var (http, _) = await SignedInAsync(hub);
        using (http)
        {
            var (_, unknown) = await hub.GraphqlAsync(http, Persisted(new string('0', 64)));
            Assert.NotNull(unknown?["errors"]?[0]);
            Assert.Null(unknown?["data"]?["viewer"]);
            var (_, text) = await hub.GraphqlAsync(http, ViewerText);
            Assert.NotNull(text?["errors"]?[0]);
            Assert.Null(text?["data"]?["viewer"]);
        }
    }

    [Theory]
    [InlineData("Production", "false", true)]
    [InlineData("Development", "true", false)]
    [InlineData("Production", "yes", false)]
    [InlineData("Development", "", true)] // empty = unset: the environment decides, no Error
    public async Task PersistedOnly_Config_DecidesTextQueries_MalformedClosed(string environment, string value,
        bool textRuns)
    {
        using var logs = new LogCapture();
        await using var site = await LiveHubFixture.StartAsync(environment: environment,
            args: [$"--Site:PersistedOnly={value}"],
            configure: b => b.Logging.AddProvider(logs));
        var (http, _) = await SignedInAsync(site);
        using (http)
        {
            var (_, text) = await site.GraphqlAsync(http, ViewerText);
            Assert.Equal(textRuns, text?["data"]?["viewer"]?["name"] is not null);
            Assert.Equal(textRuns, text?["errors"] is null);
            // positive control: the persisted id runs in every case
            Assert.NotNull(
                (await site.GraphqlAsync(http, Persisted(LiveHubFixture.ViewerQueryId))).Body?["data"]?["viewer"]);
        }

        var malformed = value == "yes";
        Assert.Equal(malformed ? 1 : 0,
            logs.Entries.Count(e =>
                e.Level >= LogLevel.Error && e.Message.Contains("Site:PersistedOnly", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task PersistedOperation_KnownId_Runs()
    {
        var (http, _) = await SignedInAsync(hub);
        using (http)
        {
            var (status, body) = await hub.GraphqlAsync(http, Persisted(LiveHubFixture.ViewerQueryId));
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal("owner", body?["data"]?["viewer"]?["name"]?.GetValue<string>());
        }
    }

    [Fact]
    public async Task GraphQl_Get_Refused()
    {
        var (http, _) = await SignedInAsync(hub);
        using (http)
        {
            using var request =
                new HttpRequestMessage(HttpMethod.Get, "/graphql?query=%7B%20viewer%20%7B%20name%20%7D%20%7D");
            request.Headers.Add("Origin", hub.Origin);
            using var response = await http.SendAsync(request, Ct);
            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.DoesNotContain("owner", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task EcoUntil_FlagOn_Returned()
    {
        var flag = Path.Combine(_tmp, "power-mode.json");
        await using var dev =
            await LiveHubFixture.StartAsync(environment: "Development", args: [$"--Site:EcoFlagPath={flag}"]);
        var until = new DateTimeOffset(DateTime.Today.AddDays(1),
            TimeZoneInfo.Local.GetUtcOffset(DateTime.Today.AddDays(1)));
        var since = until.AddDays(-2);
        await File.WriteAllTextAsync(flag, JsonSerializer.Serialize(new
        {
            mode = "eco", since = since.ToString("o", CultureInfo.InvariantCulture),
            until = until.ToString("o", CultureInfo.InvariantCulture)
        }), Ct);
        var (http, _) = await SignedInAsync(dev);
        using (http)
        {
            const string Query = "{\"query\":\"{ hubStatus { eco { since until } } }\"}";
            var (_, on) = await dev.GraphqlAsync(http, Query);
            Assert.Equal(until,
                DateTimeOffset.Parse(on?["data"]?["hubStatus"]?["eco"]?["until"]?.GetValue<string>() ?? "",
                    CultureInfo.InvariantCulture));
            Assert.Equal(since,
                DateTimeOffset.Parse(on?["data"]?["hubStatus"]?["eco"]?["since"]?.GetValue<string>() ?? "",
                    CultureInfo.InvariantCulture));
            File.Delete(flag);
            var (_, off) = await dev.GraphqlAsync(http, Query);
            Assert.NotNull(off?["data"]?["hubStatus"]);
            Assert.Null(off?["data"]?["hubStatus"]?["eco"]);
        }
    }

    [Fact]
    public async Task SignIn_UnknownCredential_401()
    {
        using var http = hub.TcpClient(new CookieContainer());
        using var stranger = new SoftPasskey();
        stranger.CreateAttestation("{\"challenge\":\"AA\",\"user\":{\"id\":\"c3RyYW5nZXI\"}}",
            hub.Origin); // a handle, never registered
        using var response = await hub.SignInAsync(http, stranger);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await hub.GraphqlAsync(http, Persisted(LiveHubFixture.ViewerQueryId))).Status);
    }

    // sign-in returns to the page that asked, an internal path only
    [Fact]
    public async Task SignIn_Registered_ReturnsToAnInternalPathOnly()
    {
        var (enrolled, passkey) = await SignedInAsync(hub);
        enrolled.Dispose();
        using (passkey)
        {
            using var http = hub.TcpClient(new CookieContainer());
            using var inside = await hub.SignInAsync(http, passkey, "/tasks/DM-1?view=board");
            Assert.Equal(HttpStatusCode.OK, inside.StatusCode);
            Assert.Equal("/tasks/DM-1?view=board",
                JsonNode.Parse(await inside.Content.ReadAsStringAsync(Ct))?["returnTo"]?.GetValue<string>());
            Assert.Equal(HttpStatusCode.OK,
                (await hub.GraphqlAsync(http, Persisted(LiveHubFixture.ViewerQueryId))).Status);
            using var outside = await hub.SignInAsync(http, passkey, "//evil.example/x");
            Assert.Equal("/tasks",
                JsonNode.Parse(await outside.Content.ReadAsStringAsync(Ct))?["returnTo"]?.GetValue<string>());
        }
    }

    [Theory]
    [InlineData("/tasks/DM-1?x=1#n", "/tasks/DM-1?x=1#n")]
    [InlineData("/", "/")]
    [InlineData(null, "/tasks")]
    [InlineData("", "/tasks")]
    [InlineData("//evil.example", "/tasks")]
    [InlineData("/\\evil.example", "/tasks")]
    [InlineData("https://evil.example/", "/tasks")]
    [InlineData("javascript:alert(1)", "/tasks")]
    [InlineData("tasks", "/tasks")]
    [InlineData("/tasks\r\nX: y", "/tasks")]
    public void ReturnPath_InternalOnly(string? asked, string expected)
    {
        Assert.Equal(expected, SiteHosting.ReturnPath(asked));
    }

    // a fresh assertion of the passkey buys one grant for the action and subject it names
    [Fact]
    public async Task StepUp_FreshAssertion_IssuesAGrant_AnonymousRefused()
    {
        using (var anonymous = hub.TcpClient())
        {
            using var ask = hub.Post("/auth/stepup/options", "{\"action\":\"remove-passkey\",\"subject\":\"k1\"}");
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(ask, Ct)).StatusCode);
        }

        var (http, passkey) = await SignedInAsync(hub);
        using (http)
        using (passkey)
        {
            using var ask = hub.Post("/auth/stepup/options", "{\"action\":\"remove-passkey\",\"subject\":\"k1\"}");
            using var options = await http.SendAsync(ask, Ct);
            Assert.Equal(HttpStatusCode.OK, options.StatusCode);
            var assertion = passkey.CreateAssertion(await options.Content.ReadAsStringAsync(Ct), hub.Origin);
            using var complete = hub.Post("/auth/stepup/complete",
                $"{{\"action\":\"remove-passkey\",\"subject\":\"k1\",\"credential\":{assertion}}}");
            using var done = await http.SendAsync(complete, Ct);
            Assert.Equal(HttpStatusCode.OK, done.StatusCode);
            var grant = JsonNode.Parse(await done.Content.ReadAsStringAsync(Ct))?["grant"]?.GetValue<string>();
            // the grant is this sign-in's: the step-up's own write (the passkey's sign count) carries the session
            var session =
                hub.Text("SELECT Session FROM log_Change WHERE Entity = 'site-passkey' ORDER BY Seq DESC LIMIT 1")![
                    "site:".Length..];
            var grants = hub.App.Services.GetRequiredService<IStepUpGrants>();
            Assert.False(grants.Consume(grant!, "remove-passkey", "k2", session));
            Assert.False(grants.Consume(grant!, "remove-passkey", "k1", "another-session"));
            Assert.True(grants.Consume(grant!, "remove-passkey", "k1", session));
        }
    }

    [Fact]
    public async Task StepUp_CompletionForAnotherSubject_NoGrant()
    {
        var (http, passkey) = await SignedInAsync(hub);
        using (http)
        using (passkey)
        {
            using var ask = hub.Post("/auth/stepup/options", "{\"action\":\"remove-passkey\",\"subject\":\"k1\"}");
            using var options = await http.SendAsync(ask, Ct);
            var assertion = passkey.CreateAssertion(await options.Content.ReadAsStringAsync(Ct), hub.Origin);
            using var complete = hub.Post("/auth/stepup/complete",
                $"{{\"action\":\"remove-passkey\",\"subject\":\"k2\",\"credential\":{assertion}}}");
            using var done = await http.SendAsync(complete, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, done.StatusCode);
            Assert.DoesNotContain("grant", await done.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }
    }

    // a sign-out ends the sign-in server-side, not only in this browser
    [Fact]
    public async Task SignOut_CopiedCookie_RefusedWithinTheStampCheck()
    {
        await using var own = await LiveHubFixture.StartAsync();
        var cookies = new CookieContainer();
        using var http = own.TcpClient(cookies);
        using var passkey = new SoftPasskey();
        Assert.Equal(HttpStatusCode.NoContent, await own.EnrollAsync(http, passkey));
        using var thief = own.TcpClient(own.Copy(cookies));
        Assert.Equal(HttpStatusCode.OK,
            (await own.GraphqlAsync(thief, Persisted(LiveHubFixture.ViewerQueryId))).Status);

        using var signOut = own.Post("/auth/signout", "{}");
        Assert.Equal(HttpStatusCode.NoContent, (await http.SendAsync(signOut, Ct)).StatusCode);
        own.Time.Advance(SiteHosting.StampCheck + TimeSpan.FromSeconds(1));

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await own.GraphqlAsync(thief, Persisted(LiveHubFixture.ViewerQueryId))).Status);
    }

    [Fact]
    public void StepUp_GrantSingleUse_AndBound()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var grants = new StepUpGrants(time);
        var id = grants.Issue("switch", "dirA", "s1");
        Assert.False(grants.Consume(id, "switch", "dirB", "s1"));
        Assert.False(grants.Consume(id, "remove-passkey", "dirA", "s1"));
        Assert.False(grants.Consume(id, "switch", "dirA", "s2"));
        Assert.True(grants.Consume(id, "switch", "dirA", "s1"));
        Assert.False(grants.Consume(id, "switch", "dirA", "s1"));
        var late = grants.Issue("switch", "dirA", "s1");
        time.Advance(TimeSpan.FromMinutes(2) + TimeSpan.FromMilliseconds(1));
        Assert.False(grants.Consume(late, "switch", "dirA", "s1"));
        Assert.False(grants.Consume("not-a-grant", "switch", "dirA", "s1"));
    }

    [Fact]
    public void StepUp_BindingTakenOnce_ForItsActionSubjectAndSession()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var grants = new StepUpGrants(time);
        grants.Bind("c1", "switch", "dirA", "s1");
        Assert.False(grants.TakeBinding("c1", "switch", "dirB", "s1")); // used up by the attempt
        Assert.False(grants.TakeBinding("c1", "switch", "dirA", "s1"));
        grants.Bind("c2", "switch", "dirA", "s1");
        Assert.False(grants.TakeBinding("c2", "switch", "dirA", "s2"));
        grants.Bind("c3", "switch", "dirA", "s1");
        Assert.True(grants.TakeBinding("c3", "switch", "dirA", "s1"));
        grants.Bind("c4", "switch", "dirA", "s1");
        time.Advance(StepUpGrants.CeremonyLifetime + TimeSpan.FromMilliseconds(1));
        Assert.False(grants.TakeBinding("c4", "switch", "dirA", "s1"));
    }

    /// <summary>A signed-in client: a new passkey enrolled through a fresh link.</summary>
    private static async Task<(HttpClient Http, SoftPasskey Passkey)> SignedInAsync(LiveHubFixture site)
    {
        var session = await SiteSession.SignInAsync(site);
        return (session.Http, session.Passkey);
    }

    private static string Persisted(string id)
    {
        return $"{{\"id\":\"{id}\",\"variables\":{{}}}}";
    }
}
