using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Core;
using HotChocolate.Execution;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

public sealed partial class SigninLinkTests
{
    /// <summary>Read from the schema itself, so a mutation added later is covered.</summary>
    private static async Task<IReadOnlyList<string>> MutationsAsync(LiveHubFixture site)
    {
        var executor = await site.App.Services.GetRequiredService<IRequestExecutorProvider>()
            .GetExecutorAsync(cancellationToken: Ct);
        return [.. executor.Schema.MutationType!.Fields.Where(f => !f.IsIntrospectionField).Select(f => f.Name)];
    }

    // every mutation is refused for the read-only session before validation; the owner's session is the positive control
    [Fact]
    public async Task ReadOnly_EveryMutationOfTheSchema_Refused()
    {
        await using var dev = await LiveHubFixture.StartAsync(environment: "Development");
        await SeededAsync(dev);
        using var owner = await SiteSession.SignInAsync(dev);
        var (agent, _) = await ReadOnlyAsync(dev);
        using (agent)
        {
            var mutations = await MutationsAsync(dev);
            Assert.Contains("signOut", mutations, StringComparer.Ordinal);
            Assert.Contains("createTask", mutations, StringComparer.Ordinal);
            Assert.True(mutations.Count >= 25, string.Join(",", mutations));
            var log = dev.Scalar("SELECT count(*) FROM log_Change");
            var stamp = dev.Text("SELECT Stamp FROM site_UserStamp");
            foreach (var name in mutations)
            {
                var document = $"mutation {{ {name} }}";
                // refused before it is validated: a request error (HTTP 400 with the errors), never a sign-in failure
                var (status, body) = await TextAsync(dev, agent, document);
                Assert.Equal(HttpStatusCode.BadRequest, status);
                Assert.True(string.Equals(Code(body), ReadOnlySession.Code, StringComparison.Ordinal), $"{name}: {body?.ToJsonString()}");
                if (string.Equals(name, "signOut", StringComparison.Ordinal))
                    continue; // valid without arguments: the owner's would run (the persisted test is its positive control)
                var control = await owner.QueryAsync(document);
                Assert.NotNull(control?["errors"]?[0]); // the schema's own answer to the incomplete document
                Assert.NotEqual(ReadOnlySession.Code, Code(control), StringComparer.Ordinal);
            }

            // valid mutations too: the write never runs
            foreach (var valid in (string[])
                     [
                         "mutation { createTask(input: { project: \"DM\", title: \"by the agent\" }, key: \"k1\") { id } }",
                         "mutation { signOut }", "mutation A { signOut } query B { viewer { name } }"
                     ])
                Assert.Equal(ReadOnlySession.Code, Code((await TextAsync(dev, agent, valid)).Body));
            Assert.Equal(log, dev.Scalar("SELECT count(*) FROM log_Change"));
            Assert.Equal(stamp, dev.Text("SELECT Stamp FROM site_UserStamp"));
            Assert.Equal(0L, dev.Scalar("SELECT count(*) FROM ubt_Task"));
            Assert.Equal(1L,
                dev.Scalar(
                    "SELECT count(*) FROM log_Change WHERE Session LIKE 'site:agent-%'")); // its redeem, nothing else
        }
    }

    // the installed hub runs persisted operations only: a persisted mutation is refused the same way
    [Fact]
    public async Task ReadOnly_PersistedMutation_Refused()
    {
        const string SignOut = "mutation SignOut { signOut }";
        var root = Directory.CreateDirectory(Path.Combine(_tmp, "wwwroot")).FullName;
        await File.WriteAllTextAsync(Path.Combine(root, "index.html"), LiveHubFixture.IndexHtml, Ct);
        await File.WriteAllTextAsync(Path.Combine(root, "persisted-operations.json"), JsonSerializer.Serialize(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [LiveHubFixture.ViewerQueryId] = LiveHubFixture.ViewerQuery, [Sha256(SignOut)] = SignOut
            }), Ct);
        await using var site = await LiveHubFixture.StartAsync(webRoot: root);
        using var owner = await SiteSession.SignInAsync(site);
        var (agent, _) = await ReadOnlyAsync(site);
        using (agent)
        {
            var stamp = site.Text("SELECT Stamp FROM site_UserStamp");
            var (status, body) = await site.GraphqlAsync(agent, Persisted(Sha256(SignOut)));
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal(ReadOnlySession.Code, Code(body));
            Assert.Equal(stamp, site.Text("SELECT Stamp FROM site_UserStamp"));
            Assert.Equal("owner",
                (await site.GraphqlAsync(agent, Persisted(LiveHubFixture.ViewerQueryId))).Body?["data"]?["viewer"]?
                ["name"]?.GetValue<string>());
            // positive control: the owner's session runs it
            Assert.True((await site.GraphqlAsync(owner.Http, Persisted(Sha256(SignOut)))).Body?["data"]?["signOut"]
                ?.GetValue<bool>());
        }
    }

    /// <summary>Read from the endpoint table, so a route added later is covered; <c>/graphql</c> is tested apart.</summary>
    private static List<(string Method, string Path)> WriteRoutes(LiveHubFixture site)
    {
        return
        [
            .. site.App.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(e => e.Metadata.GetMetadata<TcpOnly>() is not null && e.RoutePattern.RawText is { } raw &&
                            !raw.StartsWith("/graphql", StringComparison.Ordinal))
                .SelectMany(e =>
                    (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ??
                     ["POST", "PUT", "DELETE", "PATCH"])
                    .Where(m => m is not ("GET" or "HEAD")).Select(m =>
                        (m, "/" + Parameter().Replace(e.RoutePattern.RawText!.TrimStart('/'), "x"))))
                .Distinct()
        ];
    }

    [GeneratedRegex("\\{[^}]+\\}", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Parameter();

    [Fact]
    public async Task ReadOnly_EveryNonGetRoute_Refused_ExceptSignOut()
    {
        await using var site = await LiveHubFixture.StartAsync();
        using var owner = await SiteSession.SignInAsync(site);
        var (agent, _) = await ReadOnlyAsync(site);
        using (agent)
        {
            var routes = WriteRoutes(site);
            Assert.Contains(("POST", "/auth/passkeys/options"), routes);
            Assert.Contains(("POST", "/auth/enroll/complete"), routes);
            Assert.Contains(("POST", "/auth/signout"), routes);
            foreach (var (method, path) in routes.Where(r => !string.Equals(r.Path, "/auth/signout", StringComparison.Ordinal)))
            {
                using var request = Request(site, method, path);
                using var response = await agent.SendAsync(request, Ct);
                var body = await response.Content.ReadAsStringAsync(Ct);
                Assert.True(
                    response.StatusCode == HttpStatusCode.Forbidden &&
                    body.Contains(ReadOnlySession.Code, StringComparison.Ordinal),
                    $"{method} {path}: {(int)response.StatusCode} {body}");
                // positive control: the owner's session is answered by the endpoint itself
                using var mine = Request(site, method, path);
                using var answer = await owner.Http.SendAsync(mine, Ct);
                Assert.DoesNotContain(ReadOnlySession.Code, await answer.Content.ReadAsStringAsync(Ct),
                    StringComparison.Ordinal);
            }

            // every gRPC method is on the pipe only: the session's cookie reaches none over the site's port
            var grpc = site.App.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(e => e.Metadata.GetMetadata<PipeOnly>() is not null &&
                            e.RoutePattern.RawText is { Length: > 0 } raw &&
                            !raw.Contains('{', StringComparison.Ordinal))
                .Select(e => "/" + e.RoutePattern.RawText!.TrimStart('/')).Distinct(StringComparer.Ordinal).ToList();
            Assert.Contains(grpc, p => p.EndsWith("/SiteSigninLink", StringComparison.Ordinal));
            Assert.True(grpc.Count >= 20, string.Join(",", grpc));
            foreach (var path in grpc)
            {
                using var request = Request(site, "POST", path);
                using var response = await agent.SendAsync(request, Ct);
                Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{path}: {(int)response.StatusCode}");
            }
        }
    }
}
