using System.Net;
using AgentsHub.Core;
using AgentsHub.Site;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

public sealed partial class SigninLinkTests
{
    private const string BrowserAccept =
        "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8";

    private static async Task<(HttpStatusCode Status, string? Type, string Body, bool Cookie, string? Cache)> OpenAsync(
        LiveHubFixture site, Uri link, string? accept)
    {
        using var http = site.TcpClient(new CookieContainer());
        using var request = new HttpRequestMessage(HttpMethod.Get, link);
        if (accept is not null)
            Assert.True(request.Headers.TryAddWithoutValidation("Accept", accept));
        using var response = await http.SendAsync(request, Ct);
        return (response.StatusCode, response.Content.Headers.ContentType?.MediaType,
            await response.Content.ReadAsStringAsync(Ct), response.Headers.Contains("Set-Cookie"),
            response.Headers.CacheControl?.ToString());
    }

    // a first-time user's browser showed the raw JSON as the whole page: it gets the site's page with the reason, same status
    [Fact]
    public async Task Redeem_NoSiteUser_BrowserGetsThePage_OthersKeepTheJson()
    {
        await using var site = await LiveHubFixture.StartAsync();
        var token = (await site.App.Services.GetRequiredService<ISiteService>()
            .IssueSigninLinkAsync(120, null, ChangeContext.Owner, Ct)).Token;

        var page = await OpenAsync(site, Redeem(token), BrowserAccept);

        Assert.Equal((HttpStatusCode.Conflict, "text/html", false), (page.Status, page.Type, page.Cookie));
        Assert.Equal("<!doctype html><meta name=\"signin-link-refused\" content=\"no-site-user\"><title>test site</title>",
            page.Body);
        foreach (var accept in (string?[])[null, "*/*", "application/json", "application/json, text/html"])
        {
            var json = await OpenAsync(site, Redeem(token), accept);
            Assert.Equal((HttpStatusCode.Conflict, "application/json", false), (json.Status, json.Type, json.Cookie));
            Assert.Equal("{\"error\":\"no-site-user\",\"command\":\"aghub site enroll\"}", json.Body);
        }
    }

    [Fact]
    public async Task Redeem_DeadLink_BrowserGetsThePage_OthersKeepTheJson()
    {
        var link = new Uri(ReadOnlySession.RedeemPath, UriKind.Relative);

        var page = await OpenAsync(hub, link, BrowserAccept);
        var json = await OpenAsync(hub, link, null);

        // a stored refusal would answer for a link that works
        Assert.Equal(("no-store", "no-store"), (page.Cache, json.Cache));
        Assert.Equal((HttpStatusCode.Gone, "text/html"), (page.Status, page.Type));
        Assert.Contains("<meta name=\"signin-link-refused\" content=\"link-used-or-expired\">", page.Body,
            StringComparison.Ordinal);
        Assert.Equal((HttpStatusCode.Gone, "{\"error\":\"link-used-or-expired\",\"command\":\"aghub site signin-link\"}"),
            (json.Status, json.Body));
    }
}
