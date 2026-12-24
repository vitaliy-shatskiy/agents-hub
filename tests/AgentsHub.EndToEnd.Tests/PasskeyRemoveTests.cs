using System.Buffers.Text;
using System.Net;
using AgentsHub.Core;
using AgentsHub.Site;
using AgentsHub.Storage;
using Microsoft.Extensions.DependencyInjection;
using static AgentsHub.EndToEnd.Tests.PasskeyApiKit;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A removal that cannot happen keeps the grant.</summary>
public sealed class PasskeyRemoveTests
{
    [Fact]
    public async Task RemovePasskey_GoneOrLast_GrantNotConsumed()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        using var b = await EnrolledAsync(hub);
        var id = await NodeIdAsync(hub, a, b.Passkey);
        var grant = await StepUpAsync(hub, a, "remove-passkey", Id(b.Passkey));
        var session =
            hub.Text("SELECT Session FROM log_Change WHERE Entity = 'site-passkey' ORDER BY Seq DESC LIMIT 1")![
                "site:".Length..];
        var site = hub.App.Services.GetRequiredService<ISiteService>();
        await site.RemovePasskeyAsync(Base64Url.DecodeFromChars(Id(b.Passkey)), ChangeContext.Owner, Ct);
        var (_, gone) = await RemoveAsync(hub, a, id, grant);
        var error = gone?["errors"]?[0];
        Assert.Equal(("NOT_FOUND", "passkey not found"),
            (error?["extensions"]?["code"]?.GetValue<string>(), error?["message"]?.GetValue<string>()));
        // the last of its host name: refused before the grant is spent
        var last = await StepUpAsync(hub, a, "remove-passkey", Id(a.Passkey));
        var (_, body) = await RemoveAsync(hub, a, await NodeIdAsync(hub, a, a.Passkey), last);
        Assert.Equal("REFUSED", body?["errors"]?[0]?["extensions"]?["code"]?.GetValue<string>());
        var grants = hub.App.Services.GetRequiredService<IStepUpGrants>();
        Assert.True(grants.Consume(grant, "remove-passkey", Id(b.Passkey), session));
        Assert.True(grants.Consume(last, "remove-passkey", Id(a.Passkey), session));
    }

    [Fact]
    public async Task RemovePasskey_LastOfHostname_RefusedEvenWithGrant()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        // removal counts per host name: another host's passkey does not make this one removable
        await hub.App.Services.GetRequiredService<ISiteService>()
            .AddOrUpdatePasskeyAsync(OtherHostPasskey(), "other.example", ChangeContext.Owner, Ct);
        var list = await ListAsync(hub, a);
        Assert.Equal(2, list["hostnames"]!.GetValue<int>());
        Assert.All(Items(list), p => Assert.False(p["removable"]!.GetValue<bool>()));

        var grant = await StepUpAsync(hub, a, "remove-passkey", Id(a.Passkey));
        var (_, body) = await RemoveAsync(hub, a, await NodeIdAsync(hub, a, a.Passkey), grant);
        var error = body?["errors"]?[0];
        Assert.Equal("REFUSED", error?["extensions"]?["code"]?.GetValue<string>());
        Assert.Equal(
            "Add another passkey for localhost first. To recover without one: aghub site enroll in an elevated session.",
            error?["message"]?.GetValue<string>());
        Assert.Equal(2, Items(await ListAsync(hub, a)).Count);
    }

    [Fact]
    public async Task RemovePasskey_ThisSession_StaysSignedIn()
    {
        await using var hub = await StartAsync();
        using var a = await EnrolledAsync(hub);
        using var b = await EnrolledAsync(hub);
        var grant = await StepUpAsync(hub, a, "remove-passkey", Id(a.Passkey));
        var session =
            hub.Text("SELECT Session FROM log_Change WHERE Entity = 'site-passkey' ORDER BY Seq DESC LIMIT 1")![
                "site:".Length..];
        var (_, body) = await RemoveAsync(hub, a, await NodeIdAsync(hub, a, a.Passkey), grant);
        Assert.Null(body?["errors"]);
        var removed = body?["data"]?["removePasskey"];
        Assert.True(removed?["thisSession"]?.GetValue<bool>());
        Assert.Equal("localhost", removed?["hostname"]?.GetValue<string>());
        var (status, viewer) = await hub.GraphqlAsync(a.Http, "{\"query\":\"{ viewer { name } }\"}");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("owner", viewer?["data"]?["viewer"]?["name"]?.GetValue<string>());
        Assert.Equal(Id(b.Passkey), Single(await ListAsync(hub, a))["credentialId"]!.GetValue<string>());
        // the grant was used (b is now the last passkey, so a second removal is refused before any grant is looked at)
        Assert.False(hub.App.Services.GetRequiredService<IStepUpGrants>()
            .Consume(grant, "remove-passkey", Id(a.Passkey), session));
    }
}
