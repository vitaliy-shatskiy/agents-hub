using System.Net;
using System.Text.Json;
using static AgentsHub.EndToEnd.Tests.PasskeyApiKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Step-up grants: what is refused and what a sign-out ends.</summary>
public sealed class PasskeyStepUpTests
{
    [Theory]
    [InlineData("add-passkey-ceremony")]
    [InlineData("passkey-creation")]
    [InlineData("switch")]
    [InlineData("bogus")]
    public async Task StepUp_UnknownOrInternalAction_Refused(string action)
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        var body = $"{{\"action\":{JsonSerializer.Serialize(action)},\"subject\":\"new\"}}";
        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(a.Http, hub.Post("/auth/stepup/options", body)));
        // positive control: a known action
        Assert.Equal(HttpStatusCode.OK,
            await StatusAsync(a.Http,
                hub.Post("/auth/stepup/options", "{\"action\":\"add-passkey\",\"subject\":\"new\"}")));
    }

    // step-ups and creations keep separate bindings: a step-up's challenge must never complete an add
    [Fact]
    public async Task AddPasskey_StepUpChallengeAtComplete_Refused()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        using var ask = hub.Post("/auth/stepup/options", "{\"action\":\"add-passkey\",\"subject\":\"new\"}");
        using var options = await a.Http.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.OK, options.StatusCode);
        using var made = new SoftPasskey();
        var credential = made.CreateAttestation(await options.Content.ReadAsStringAsync(Ct), hub.Origin);
        Assert.Equal(HttpStatusCode.Unauthorized,
            await StatusAsync(a.Http, hub.Post("/auth/passkeys/complete", $"{{\"credential\":{credential}}}")));
        Assert.Single(Items(await ListAsync(hub, a)));
    }

    // a sign-out ends every session; a copied cookie spends no grant or ceremony minted before
    [Fact]
    public async Task SignOut_GrantsAndCeremoniesMintedBefore_Refused()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        using var b = await EnrolledAsync(hub);
        var removal = await StepUpAsync(hub, a, "remove-passkey", Id(b.Passkey));
        var id = await NodeIdAsync(hub, a, b.Passkey);
        var json = await AddOptionsAsync(hub, a);
        using var thief = new Client(hub, a.Passkey, hub.Copy(a.Cookies));
        Assert.Equal(HttpStatusCode.NoContent, await StatusAsync(a.Http, hub.Post("/auth/signout", "{}")));

        Assert.Equal("STEP_UP_REQUIRED",
            await RemoveErrorAsync(hub, thief, id, removal)); // the copy still answers: not a 401
        using var added = new SoftPasskey();
        Assert.Equal(HttpStatusCode.Unauthorized,
            await StatusAsync(thief.Http,
                hub.Post("/auth/passkeys/complete",
                    $"{{\"credential\":{added.CreateAttestation(json, hub.Origin)}}}")));
        Assert.Equal(2, Items(await ListAsync(hub, thief)).Count);
    }

    [Fact]
    public async Task AddPasskey_Anonymous_401()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        using var anonymous = hub.TcpClient(new CookieContainer());
        Assert.Equal(HttpStatusCode.Unauthorized,
            await StatusAsync(anonymous, hub.Post("/auth/passkeys/options", "{\"grant\":\"x\"}")));
        Assert.Equal(HttpStatusCode.Unauthorized,
            await StatusAsync(anonymous, hub.Post("/auth/passkeys/complete", "{\"credential\":{}}")));
        Assert.Equal(HttpStatusCode.Unauthorized, (await hub.GraphqlAsync(anonymous, Json(ListQuery, null))).Status);
    }
}
