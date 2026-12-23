using System.Net;
using AgentsHub.Core;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using static AgentsHub.EndToEnd.Tests.PasskeyApiKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A cookie alone never adds or removes a passkey; a grant serves only its own passkey and session.</summary>
public sealed class PasskeyApiTests
{
    [Fact]
    public async Task Passkeys_ListThisSessionAndRemovable()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        var alone = Single(await ListAsync(hub, a));
        Assert.Equal(Id(a.Passkey), alone["credentialId"]!.GetValue<string>());
        Assert.Equal("localhost", alone["hostname"]!.GetValue<string>());
        Assert.True(alone["thisSession"]!.GetValue<bool>());
        Assert.False(alone["removable"]!.GetValue<bool>()); // the last of its host name

        using var b = await EnrolledAsync(hub);
        var fromA = await ListAsync(hub, a);
        Assert.Equal(1, fromA["hostnames"]!.GetValue<int>());
        Assert.Equal([true, false], Items(fromA).Select(p => p["thisSession"]!.GetValue<bool>()));
        Assert.All(Items(fromA), p => Assert.True(p["removable"]!.GetValue<bool>()));
        Assert.Equal([false, true], Items(await ListAsync(hub, b)).Select(p => p["thisSession"]!.GetValue<bool>()));

        // a sign-in (not an enrolment) marks its passkey too
        using var c = new Client(hub, a.Passkey);
        using (var signIn = await hub.SignInAsync(c.Http, a.Passkey))
        {
            Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        }

        Assert.Equal([true, false], Items(await ListAsync(hub, c)).Select(p => p["thisSession"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task ThisSession_SurvivesStampRefresh()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        Assert.True(Single(await ListAsync(hub, a))["thisSession"]!.GetValue<bool>());
        var signedIn = SignInCookie(hub, a);
        hub.Time.Advance(SiteHosting.StampCheck + TimeSpan.FromSeconds(1));
        Assert.True(Single(await ListAsync(hub, a))["thisSession"]!
            .GetValue<bool>()); // the request that refreshes the principal
        // the refresh wrote a new cookie (the stamp is unchanged, so the one before stays valid until it expires or a sign-out rotates it)
        var refreshed = SignInCookie(hub, a);
        Assert.NotEqual(signedIn, refreshed);
        Assert.True(Single(await ListAsync(hub, a))["thisSession"]!.GetValue<bool>()); // the refreshed cookie
        Assert.Equal(refreshed,
            SignInCookie(hub, a)); // issued now: not checked, so not written, again within the interval
    }

    private static string SignInCookie(LiveHubFixture hub, Client client)
    {
        var name = hub.App.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme).Cookie.Name!;
        return client.Cookies.GetCookies(new Uri(hub.Origin))[name]?.Value ??
               throw new InvalidOperationException("no sign-in cookie");
    }

    [Fact]
    public async Task RemovePasskey_WithoutGrant_Refused()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        using var b = await EnrolledAsync(hub);
        var error = await RemoveErrorAsync(hub, a, await NodeIdAsync(hub, a, b.Passkey), "x");
        Assert.Equal("STEP_UP_REQUIRED", error);
        Assert.Equal(2, Items(await ListAsync(hub, a)).Count);
    }

    [Fact]
    public async Task RemovePasskey_GrantForOtherPasskey_Refused()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        using var b = await EnrolledAsync(hub);
        using var c = await EnrolledAsync(hub);
        var grant = await StepUpAsync(hub, a, "remove-passkey", Id(b.Passkey));
        Assert.Equal("STEP_UP_REQUIRED", await RemoveErrorAsync(hub, a, await NodeIdAsync(hub, a, c.Passkey), grant));
        Assert.Equal(3, Items(await ListAsync(hub, a)).Count);
        // the grant was left as it was: it removes the passkey it names
        var (_, done) = await RemoveAsync(hub, a, await NodeIdAsync(hub, a, b.Passkey), grant);
        Assert.Null(done?["errors"]);
        Assert.Equal([Id(a.Passkey), Id(c.Passkey)],
            Items(await ListAsync(hub, a)).Select(p => p["credentialId"]!.GetValue<string>()));
    }

    [Fact]
    public async Task RemovePasskey_GrantForOtherAction_Refused()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        using var b = await EnrolledAsync(hub);
        var grant = await StepUpAsync(hub, a, "add-passkey", Id(b.Passkey));
        Assert.Equal("STEP_UP_REQUIRED", await RemoveErrorAsync(hub, a, await NodeIdAsync(hub, a, b.Passkey), grant));
        Assert.Equal(2, Items(await ListAsync(hub, a)).Count);
    }

    [Fact]
    public async Task RemovePasskey_GrantFromOtherSession_Refused()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        using var b = await EnrolledAsync(hub);
        var grant = await StepUpAsync(hub, a, "remove-passkey", Id(b.Passkey));
        var id = await NodeIdAsync(hub, a, b.Passkey);
        Assert.Equal("STEP_UP_REQUIRED", await RemoveErrorAsync(hub, b, id, grant));
        Assert.Equal(2, Items(await ListAsync(hub, a)).Count);
        // positive control: the session the grant was issued in
        Assert.Null((await RemoveAsync(hub, a, id, grant)).Body?["errors"]);
        Assert.Single(Items(await ListAsync(hub, a)));
    }
}
