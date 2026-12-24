using System.Net;
using System.Text.Json.Nodes;
using static AgentsHub.EndToEnd.Tests.PasskeyApiKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Adding a passkey: the step-up it needs and the ceremony's session, options and state.</summary>
public sealed class PasskeyAddTests
{
    [Fact]
    public async Task AddPasskey_WithoutStepUp_Refused()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(a.Http, hub.Post("/auth/passkeys/options", "{}")));
        Assert.Equal(HttpStatusCode.Forbidden,
            await StatusAsync(a.Http, hub.Post("/auth/passkeys/options", "{\"grant\":\"x\"}")));
        // a grant for another action, or another subject, is no step-up for adding
        var removal = await StepUpAsync(hub, a, "remove-passkey", "new");
        Assert.Equal(HttpStatusCode.Forbidden,
            await StatusAsync(a.Http, hub.Post("/auth/passkeys/options", $"{{\"grant\":\"{removal}\"}}")));
        var otherSubject = await StepUpAsync(hub, a, "add-passkey", Id(a.Passkey));
        Assert.Equal(HttpStatusCode.Forbidden,
            await StatusAsync(a.Http, hub.Post("/auth/passkeys/options", $"{{\"grant\":\"{otherSubject}\"}}")));
        Assert.Single(Items(await ListAsync(hub, a)));
    }

    [Fact]
    public async Task AddPasskey_WithStepUp_Added()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        var grant = await StepUpAsync(hub, a, "add-passkey", "new");
        using var ask = hub.Post("/auth/passkeys/options", $"{{\"grant\":\"{grant}\"}}");
        using var options = await a.Http.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.OK, options.StatusCode);
        var json = await options.Content.ReadAsStringAsync(Ct);
        // the browser is told which passkeys exist already
        Assert.Equal([Id(a.Passkey)],
            JsonNode.Parse(json)?["excludeCredentials"]?.AsArray().Select(c => c?["id"]?.GetValue<string>()));
        // the grant is single use: a second options call with it is refused
        Assert.Equal(HttpStatusCode.Forbidden,
            await StatusAsync(a.Http, hub.Post("/auth/passkeys/options", $"{{\"grant\":\"{grant}\"}}")));

        using var added = new SoftPasskey();
        var credential = added.CreateAttestation(json, hub.Origin);
        Assert.Equal(HttpStatusCode.NoContent,
            await StatusAsync(a.Http, hub.Post("/auth/passkeys/complete", $"{{\"credential\":{credential}}}")));
        var list = Items(await ListAsync(hub, a));
        Assert.Equal([Id(a.Passkey), Id(added)], list.Select(p => p["credentialId"]!.GetValue<string>()));
        Assert.Equal([true, false],
            list.Select(p => p["thisSession"]!.GetValue<bool>())); // the session keeps its passkey
        // the new passkey signs in
        using var other = new Client(hub, added);
        using var signIn = await hub.SignInAsync(other.Http, added);
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
    }

    [Fact]
    public async Task AddPasskey_CompleteFromOtherSession_Refused()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        using var b = await EnrolledAsync(hub);
        var grant = await StepUpAsync(hub, a, "add-passkey", "new");
        using var ask = hub.Post("/auth/passkeys/options", $"{{\"grant\":\"{grant}\"}}");
        using var options = await a.Http.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.OK, options.StatusCode);
        using var added = new SoftPasskey();
        var credential = added.CreateAttestation(await options.Content.ReadAsStringAsync(Ct), hub.Origin);
        // session B holds A's ceremony state too (every cookie but the sign-in): only the session binding stops it
        foreach (Cookie cookie in a.Cookies.GetCookies(new Uri(hub.Origin)))
            if (!cookie.Name.Contains(".Application", StringComparison.Ordinal))
                b.Cookies.Add(cookie);
        Assert.Equal(HttpStatusCode.Unauthorized,
            await StatusAsync(b.Http, hub.Post("/auth/passkeys/complete", $"{{\"credential\":{credential}}}")));
        Assert.Equal(2, Items(await ListAsync(hub, a)).Count);
    }

    [Fact]
    public async Task AddPasskey_CompleteWithoutOptions_Refused()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        using var made = new SoftPasskey();
        var credential =
            made.CreateAttestation(
                "{\"challenge\":\"bWFkZS11cA\",\"rp\":{\"id\":\"localhost\"},\"user\":{\"id\":\"c3RyYW5nZXI\"}}",
                hub.Origin);
        Assert.Equal(HttpStatusCode.Unauthorized,
            await StatusAsync(a.Http, hub.Post("/auth/passkeys/complete", $"{{\"credential\":{credential}}}")));
        Assert.Single(Items(await ListAsync(hub, a)));
    }

    // the narrow fault: Identity's ceremony state is gone (its cookie expired) after a valid options call
    [Fact]
    public async Task AddPasskey_CeremonyStateGone_400_NothingAdded()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        var json = await AddOptionsAsync(hub, a);
        foreach (Cookie cookie in a.Cookies.GetCookies(new Uri(hub.Origin)))
            if (cookie.Name.Contains("TwoFactorUserId", StringComparison.Ordinal))
                cookie.Expired = true;
        using var added = new SoftPasskey();
        using var request = hub.Post("/auth/passkeys/complete",
            $"{{\"credential\":{added.CreateAttestation(json, hub.Origin)}}}");
        using var response = await a.Http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("attestation-failed", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Single(Items(await ListAsync(hub, a)));
    }

    // Identity keeps one ceremony state per browser: a step-up started mid-add replaces the creation state
    [Fact]
    public async Task AddPasskey_StepUpMidAdd_400()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        var json = await AddOptionsAsync(hub, a);
        Assert.Equal(HttpStatusCode.OK,
            await StatusAsync(a.Http,
                hub.Post("/auth/stepup/options", "{\"action\":\"remove-passkey\",\"subject\":\"k1\"}")));
        using var added = new SoftPasskey();
        Assert.Equal(HttpStatusCode.BadRequest,
            await StatusAsync(a.Http,
                hub.Post("/auth/passkeys/complete",
                    $"{{\"credential\":{added.CreateAttestation(json, hub.Origin)}}}")));
        Assert.Single(Items(await ListAsync(hub, a)));
    }
}
