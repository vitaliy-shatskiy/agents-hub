using System.Buffers.Text;
using System.Net;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AgentsHub.Site;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The one-time passkey enrolment link: issued to an elevated owner only, used once, 10 minutes.</summary>
public sealed class EnrollTests(LiveHubFixture hub) : IClassFixture<LiveHubFixture>, IDisposable
{
    private const string ByCredential = "SELECT count(*) FROM site_Passkey WHERE CredentialId = $id";

    private readonly string _tmp = Directory
        .CreateDirectory(Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"))).FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Directory.Delete(_tmp, true);
    }

    [Fact]
    public async Task EnrollToken_NotOwner_Refused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "the owner rule reads the pipe client's token");
        var before = hub.Scalar("SELECT count(*) FROM site_EnrollToken");
        var stem = Path.Combine(_tmp, "restricted");
        var (script, output, error) = (stem + ".cmd", stem + ".out", stem + ".err");
        await File.WriteAllLinesAsync(script,
        [
            "@echo off", "chcp 65001 >nul", $"set \"AGHUB_PIPE={hub.PipeName}\"", $"set \"LOCALAPPDATA={_tmp}\"",
            $"\"{AghubRunner.Exe}\" site enroll >\"{output}\" 2>\"{error}\"", "exit /b %ERRORLEVEL%"
        ], new UTF8Encoding(false), Ct);

        var exit = OperatingSystem.IsWindows()
            ? await RestrictedProcess.RunAsync($"cmd.exe /d /c \"{script}\"", Ct)
            : -1;

        Assert.Equal(1, exit);
        Assert.StartsWith("error: only the owner prints a passkey enrolment link",
            await File.ReadAllTextAsync(error, Ct), StringComparison.Ordinal);
        Assert.Equal("", await File.ReadAllTextAsync(output, Ct));
        Assert.Equal(before, hub.Scalar("SELECT count(*) FROM site_EnrollToken"));
    }

    [Fact]
    public async Task EnrollToken_Owner_PrintsTheLink()
    {
        Assert.SkipUnless(Elevated(),
            "the owner is an elevated session of the hub's user (D65): run the tests elevated");
        var before = hub.Scalar("SELECT count(*) FROM site_EnrollToken");
        var info = AghubRunner.Info(hub.PipeName, _tmp);
        info.Arguments = "site enroll";
        var (exit, stdout, stderr) = await AghubRunner.RunAsync(info);
        Assert.True(exit == 0, stderr);
        Assert.Matches(
            $"^enroll\\{{url,expires\\}}: \"{Regex.Escape(hub.Origin)}/enroll#[A-Za-z0-9_-]{{43}}\",\"\\d\\d\\.\\d\\d\\.\\d{{4}} \\d\\d:\\d\\d\"\n\\z",
            stdout);
        Assert.Equal(before + 1, hub.Scalar("SELECT count(*) FROM site_EnrollToken"));
    }

    [Fact]
    public async Task Enroll_Reused_Refused()
    {
        var token = await IssueAsync();
        using var http = hub.TcpClient(new CookieContainer());
        var options = await OptionsAsync(http, token);
        using var first = new SoftPasskey();
        using var second = new SoftPasskey();
        var (attestation1, attestation2) = (first.CreateAttestation(options, hub.Origin),
            second.CreateAttestation(options, hub.Origin));

        using var done = await http.SendAsync(Complete(token, attestation1), Ct);
        Assert.Equal(HttpStatusCode.NoContent, done.StatusCode);
        Assert.Contains(done.Headers.GetValues("Set-Cookie"),
            c => c.StartsWith(".AspNetCore.Identity.Application=", StringComparison.Ordinal));

        using var again = await http.SendAsync(Complete(token, attestation2), Ct);
        Assert.Equal(HttpStatusCode.Gone, again.StatusCode);
        Assert.Contains("\"link-used-or-expired\"", await again.Content.ReadAsStringAsync(Ct),
            StringComparison.Ordinal);
        using var reopened = await http.SendAsync(hub.Post("/auth/enroll/options", Token(token)), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, reopened.StatusCode);
        Assert.Equal(1L, hub.Scalar(ByCredential, ("$id", first.CredentialId)));
        Assert.Equal(0L, hub.Scalar(ByCredential, ("$id", second.CredentialId)));
    }

    // options fetched in time, the link expiring while the authenticator is open
    [Fact]
    public async Task Enroll_Expired_Refused()
    {
        var token = await IssueAsync();
        using var http = hub.TcpClient(new CookieContainer());
        var options = await OptionsAsync(http, token);
        using var passkey = new SoftPasskey();
        var attestation = passkey.CreateAttestation(options, hub.Origin);

        hub.Time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromMilliseconds(1));

        using var done = await http.SendAsync(Complete(token, attestation), Ct);
        Assert.Equal(HttpStatusCode.Gone, done.StatusCode);
        using var reopened = await http.SendAsync(hub.Post("/auth/enroll/options", Token(token)), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, reopened.StatusCode);
        Assert.Equal(0L, hub.Scalar(ByCredential, ("$id", passkey.CredentialId)));
    }

    [Fact]
    public async Task Enroll_WrongToken_Refused()
    {
        var log = hub.Scalar("SELECT count(*) FROM log_Change");
        using var http = hub.TcpClient(new CookieContainer());
        using var options =
            await http.SendAsync(hub.Post("/auth/enroll/options", Token(Base64Url.EncodeToString(new byte[32]))), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, options.StatusCode);
        using var garbage = await http.SendAsync(hub.Post("/auth/enroll/options", Token("not a token")), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, garbage.StatusCode);
        Assert.Equal(log, hub.Scalar("SELECT count(*) FROM log_Change"));
    }

    [Fact]
    public async Task Enroll_WithoutHeader_403()
    {
        var token = await IssueAsync();
        using var http = hub.TcpClient(new CookieContainer());
        using var options = await http.SendAsync(hub.Post("/auth/enroll/options", Token(token), false), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, options.StatusCode);
        using var complete = await http.SendAsync(hub.Post("/auth/enroll/complete",
            "{\"token\":" + JsonSerializer.Serialize(token) + ",\"credential\":{}}",
            false), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, complete.StatusCode);
        // the token is still live
        await OptionsAsync(http, token);
    }

    [Fact]
    public async Task Attestation_ForeignOrigin_Refused()
    {
        var token = await IssueAsync();
        using var http = hub.TcpClient(new CookieContainer());
        var options = await OptionsAsync(http, token);
        using var passkey = new SoftPasskey();

        using var done =
            await http.SendAsync(Complete(token, passkey.CreateAttestation(options, "http://localhost:5173")), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, done.StatusCode);
        Assert.Equal(0L, hub.Scalar(ByCredential, ("$id", passkey.CredentialId)));
        await OptionsAsync(http, token); // the token is still live
    }

    [Fact]
    public async Task EnrollOptions_CarryLinkExpiryAndRpId()
    {
        var link = await hub.App.Services.GetRequiredService<ISiteService>()
            .IssueEnrollTokenAsync(TimeSpan.FromMinutes(10), ChangeContext.Owner, Ct);
        using var http = hub.TcpClient(new CookieContainer());
        var body = await OptionsAsync(http, link.Token);
        var options = JsonNode.Parse(body)!;
        Assert.Equal(link.ExpiresAt, options["linkExpiresAt"]!.GetValue<DateTimeOffset>(),
            TimeSpan.FromMilliseconds(1)); // stored to the millisecond
        Assert.Equal("localhost", options["rp"]?["id"]?.GetValue<string>());
        Assert.NotNull(options["challenge"]); // still the creation options the browser parses
        Assert.DoesNotContain(link.Token, body, StringComparison.Ordinal);
    }

    private async Task<string> IssueAsync()
    {
        return (await hub.App.Services.GetRequiredService<ISiteService>()
            .IssueEnrollTokenAsync(TimeSpan.FromMinutes(10), ChangeContext.Owner, Ct)).Token;
    }

    private async Task<string> OptionsAsync(HttpClient http, string token)
    {
        using var r = await http.SendAsync(hub.Post("/auth/enroll/options", Token(token)), Ct);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await r.Content.ReadAsStringAsync(Ct);
    }

    private HttpRequestMessage Complete(string token, string credential)
    {
        return hub.Post("/auth/enroll/complete",
            "{\"token\":" + JsonSerializer.Serialize(token) + ",\"credential\":" + credential + "}");
    }

    private static string Token(string token)
    {
        return "{\"token\":" + JsonSerializer.Serialize(token) + "}";
    }

    internal static bool Elevated()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}
