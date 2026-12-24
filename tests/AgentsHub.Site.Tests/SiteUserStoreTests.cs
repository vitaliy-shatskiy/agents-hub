namespace AgentsHub.Site.Tests;

public sealed class SiteUserStoreTests : IAsyncLifetime
{
    private string _handle = "";
    private SiteTestHost _host = null!;

    private SiteUserStore Store => _host.Store;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await SiteTestHost.CreateAsync();
        _handle = (await _host.Service.EnsureUserAsync(SiteTestHost.Ctx, Ct)).UserHandle;
    }

    public ValueTask DisposeAsync()
    {
        return _host.DisposeAsync();
    }

    [Fact]
    public async Task FindByPasskeyId_ReturnsTheUser()
    {
        var user = await Store.FindByIdAsync(_handle, Ct);
        Assert.NotNull(user);
        await Store.AddOrUpdatePasskeyAsync(user, SiteTestHost.Passkey(1), Ct);

        var found = await Store.FindByPasskeyIdAsync(SiteTestHost.Passkey(1).CredentialId, Ct);
        Assert.Equal(1L, found?.Id);
        var passkey = await Store.FindPasskeyAsync(user, SiteTestHost.Passkey(1).CredentialId, Ct);
        Assert.Equal(SiteTestHost.Passkey(1).PublicKey, passkey?.PublicKey);
        Assert.True(passkey?.IsBackupEligible);
    }

    [Fact]
    public async Task RemovedPasskey_NotFound()
    {
        var user = (await Store.FindByIdAsync(_handle, Ct))!;
        await Store.AddOrUpdatePasskeyAsync(user, SiteTestHost.Passkey(1), Ct);
        await Store.AddOrUpdatePasskeyAsync(user, SiteTestHost.Passkey(2), Ct);
        await Store.RemovePasskeyAsync(user, SiteTestHost.Passkey(1).CredentialId, Ct);

        Assert.Null(await Store.FindByPasskeyIdAsync(SiteTestHost.Passkey(1).CredentialId, Ct));
        Assert.NotNull(await Store.FindByPasskeyIdAsync(SiteTestHost.Passkey(2).CredentialId, Ct));
    }

    [Fact]
    public async Task UserId_IsTheUserHandle()
    {
        Assert.Null(await Store.FindByIdAsync("1", Ct));
        var user = (await Store.FindByIdAsync(_handle, Ct))!;
        Assert.Equal(_handle, await Store.GetUserIdAsync(user, Ct));
    }

    [Fact]
    public async Task CreateAsync_NotSupported()
    {
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            Store.CreateAsync(new SiteUser(), CancellationToken.None));
    }

    [Fact]
    public async Task UpdateAsync_WritesTheStamp_StaleRevisionConflicts()
    {
        var user = (await Store.FindByIdAsync(_handle, Ct))!;
        var stale = (await Store.FindByIdAsync(_handle, Ct))!;
        await Store.SetSecurityStampAsync(user, "new-stamp", Ct);
        Assert.True((await Store.UpdateAsync(user, Ct)).Succeeded);
        Assert.Equal("new-stamp", await Store.GetSecurityStampAsync((await Store.FindByIdAsync(_handle, Ct))!, Ct));

        await Store.SetSecurityStampAsync(stale, "older", Ct);
        Assert.False((await Store.UpdateAsync(stale, Ct)).Succeeded);
        Assert.Equal("new-stamp", await Store.GetSecurityStampAsync((await Store.FindByIdAsync(_handle, Ct))!, Ct));
    }
}