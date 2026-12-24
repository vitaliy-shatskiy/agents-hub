using System.Buffers.Text;
using System.Security.Cryptography;
using AgentsHub.Site.Domain;
using AgentsHub.Site.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Site.Tests;

public sealed class SiteServiceTests : IAsyncLifetime
{
    private const string Rp = SiteTestHost.Rp;
    private SiteTestHost _host = null!;

    private SiteService Svc => _host.Service;
    private static ChangeContext Ctx => SiteTestHost.Ctx;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await SiteTestHost.CreateAsync();
    }

    public ValueTask DisposeAsync()
    {
        return _host.DisposeAsync();
    }

    [Fact]
    public async Task EnsureUser_Twice_OneRow()
    {
        await Svc.EnsureUserAsync(Ctx, Ct);
        await Svc.EnsureUserAsync(Ctx, Ct);
        Assert.Equal(1L, await _host.Hub.ScalarAsync("SELECT count(*) FROM site_User"));
        Assert.Equal(1L, await _host.Hub.ScalarAsync("SELECT count(*) FROM log_Change WHERE Entity = 'site-user'"));
    }

    [Fact]
    public async Task SecondUserRow_RefusedByTheTable()
    {
        await Svc.EnsureUserAsync(Ctx, Ct);
        var refused = Assert.Throws<SqliteException>(() =>
            _host.Hub.Sql("INSERT INTO site_User (Id, Name, UserHandle, Revision) VALUES (2, 'x', 'h', 1)"));
        Assert.Equal(275, refused.SqliteExtendedErrorCode); // SQLITE_CONSTRAINT_CHECK
    }

    [Fact]
    public async Task EnsureUser_StampNeverLogged_HandleRandom()
    {
        var view = await Svc.EnsureUserAsync(Ctx, Ct);
        var user = (await Svc.UserAsync(Ct))!;
        Assert.Equal(40, user.SecurityStamp.Length);
        Assert.Equal(43, view.UserHandle.Length);
        Assert.Equal(view.UserHandle, user.UserHandle);

        user.SecurityStamp = "ROTATED-STAMP-0123456789";
        await Svc.UpdateUserAsync(user, Ctx, Ct);
        var log = await _host.Hub.AllTextAsync("log_Change");
        Assert.DoesNotContain((await Svc.UserAsync(Ct))!.SecurityStamp, log, StringComparison.Ordinal);
        Assert.DoesNotContain(user.SecurityStamp, log, StringComparison.Ordinal);
        Assert.Equal(2L,
            await _host.Hub.ScalarAsync(
                "SELECT count(*) FROM log_Change WHERE Entity = 'site-user'"));
        await using var other = await SiteTestHost.CreateAsync();
        Assert.NotEqual(view.UserHandle, (await other.Service.EnsureUserAsync(Ctx, Ct)).UserHandle,
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task EnrollToken_StoredAsHashOnly()
    {
        var token = (await Svc.IssueEnrollTokenAsync(TimeSpan.FromMinutes(10), Ctx, Ct)).Token;
        Assert.Equal(43, token.Length); // 32 bytes, base64url
        Assert.Equal(1L, await _host.Hub.ScalarAsync("SELECT count(*) FROM site_EnrollToken"));
        Assert.DoesNotContain(token, await _host.Hub.AllTextAsync("site_EnrollToken"), StringComparison.Ordinal);
        Assert.DoesNotContain(token, await _host.Hub.AllTextAsync("log_Change"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SigninLink_HashOnlyInTheSecretTable_LogSaysReadOnly()
    {
        var link = await Svc.IssueSigninLinkAsync(30, null, Ctx, Ct);
        Assert.Equal(43, link.Token.Length);
        Assert.Equal(_host.Time.GetUtcNow() + TimeSpan.FromMinutes(30), link.ExpiresAt);
        var hash = SHA256.HashData(Base64Url.DecodeFromChars(link.Token));
        Assert.Equal(1L, await _host.Hub.ScalarAsync("SELECT count(*) FROM site_SigninLinkSecret"));
        var log = await _host.Hub.AllTextAsync("log_Change");
        foreach (var form in (string[])[link.Token, Convert.ToHexString(hash), Convert.ToBase64String(hash)])
        {
            Assert.DoesNotContain(form, log, StringComparison.Ordinal);
            Assert.DoesNotContain(form, await _host.Hub.AllTextAsync("site_SigninLink"), StringComparison.Ordinal);
        }

        Assert.Contains("read-only", log, StringComparison.Ordinal);
        Assert.Equal(1L, await _host.Hub.ScalarAsync("SELECT count(*) FROM log_Change WHERE Entity = 'signin-link'"));
    }

    [Fact]
    public async Task SigninLink_RedeemTwice_SecondNull_SessionEndsAtTheLinksExpiry()
    {
        var link = await Svc.IssueSigninLinkAsync(30, null, Ctx, Ct);
        var token = link.Token;
        _host.Time.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(link.ExpiresAt, await Svc.RedeemSigninLinkAsync(token, "agent-s1", Ctx, Ct));
        Assert.Null(await Svc.RedeemSigninLinkAsync(token, "agent-s1", Ctx, Ct));
        Assert.Equal(2L, await _host.Hub.ScalarAsync("SELECT count(*) FROM log_Change WHERE Entity = 'signin-link'"));
    }

    [Fact]
    public async Task SigninLink_LiveUntil_ReadsWithoutSpending()
    {
        var link = await Svc.IssueSigninLinkAsync(30, null, Ctx, Ct);
        Assert.Equal(link.ExpiresAt, await Svc.SigninLinkLiveUntilAsync(link.Token, Ct));
        Assert.Equal(link.ExpiresAt, await Svc.SigninLinkLiveUntilAsync(link.Token, Ct));
        Assert.Null(await Svc.SigninLinkLiveUntilAsync("not a token", Ct));
        Assert.Equal(link.ExpiresAt, await Svc.RedeemSigninLinkAsync(link.Token, "agent-s1", Ctx, Ct));
        Assert.Null(await Svc.SigninLinkLiveUntilAsync(link.Token, Ct));
    }

    [Fact]
    public async Task SigninSession_LiveUntilItsEnd_OrItsSignOut()
    {
        var link = await Svc.IssueSigninLinkAsync(30, null, Ctx, Ct);
        Assert.Null(await Svc.SigninSessionLiveUntilAsync("agent-a", Ct));
        await Svc.RedeemSigninLinkAsync(link.Token, "agent-a", Ctx, Ct);
        Assert.Equal(link.ExpiresAt, await Svc.SigninSessionLiveUntilAsync("agent-a", Ct));
        Assert.Null(await Svc.SigninSessionLiveUntilAsync("agent-b", Ct));

        Assert.True(await Svc.EndSigninSessionAsync("agent-a", Ctx, Ct));
        Assert.Null(await Svc.SigninSessionLiveUntilAsync("agent-a", Ct));
        Assert.False(await Svc.EndSigninSessionAsync("agent-a", Ctx, Ct));
        Assert.Equal(3L, await _host.Hub.ScalarAsync("SELECT count(*) FROM log_Change WHERE Entity = 'signin-link'"));

        var second = await Svc.IssueSigninLinkAsync(5, null, Ctx, Ct);
        await Svc.RedeemSigninLinkAsync(second.Token, "agent-c", Ctx, Ct);
        Assert.NotNull(await Svc.SigninSessionLiveUntilAsync("agent-c", Ct));
        _host.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.Null(await Svc.SigninSessionLiveUntilAsync("agent-c", Ct));
    }

    [Fact]
    public async Task SigninSession_KeepsTheLinksProvenance()
    {
        var made = _host.Time.GetUtcNow();
        var link = await Svc.IssueSigninLinkAsync(30, "planner", Ctx with { Session = "b2e6f013-aaaa" }, Ct);
        Assert.Null(await Svc.SigninSessionAsync("agent-p", Ct));
        _host.Time.Advance(TimeSpan.FromMinutes(2));
        await Svc.RedeemSigninLinkAsync(link.Token, "agent-p", Ctx, Ct);

        var view = await Svc.SigninSessionAsync("agent-p", Ct);
        Assert.Equal(new SigninSessionView("planner", "b2e6f013-aaaa", made, "owner", link.ExpiresAt), view);
        Assert.Null(await Svc.SigninSessionAsync("agent-other", Ct));
        Assert.Contains("\"agent\":\"planner\"", await _host.Hub.AllTextAsync("log_Change"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SigninLink_LongAgentAndSession_CutAtTheCap_MintStillWorks()
    {
        const int Cap = SigninLink.MaxProvenance;
        var agent = new string('a', Cap - 1) + "\U0001F600tail";
        var link = await Svc.IssueSigninLinkAsync(30, agent, Ctx with { Session = new string('s', 5000) }, Ct);
        await Svc.RedeemSigninLinkAsync(link.Token, "agent-long", Ctx, Ct);

        var view = (await Svc.SigninSessionAsync("agent-long", Ct))!;
        Assert.Equal(new string('a', Cap - 1) + "\U0001F600", view.Agent);
        Assert.Equal(new string('s', Cap), view.AgentSession);
    }

    [Theory]
    [InlineData(481)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task SigninLink_MinutesOutOfRange_Refused_NoRow(int minutes)
    {
        await Assert.ThrowsAsync<RefusedException>(() => Svc.IssueSigninLinkAsync(minutes, null, Ctx, Ct));
        Assert.Equal(0L, await _host.Hub.ScalarAsync("SELECT count(*) FROM site_SigninLink"));
    }

    [Fact]
    public async Task SigninLink_AtExpiry_Null_WrongToken_Null()
    {
        var token = (await Svc.IssueSigninLinkAsync(5, null, Ctx, Ct)).Token;
        Assert.Null(await Svc.RedeemSigninLinkAsync(Base64Url.EncodeToString(new byte[32]), "agent-s1", Ctx, Ct));
        Assert.Null(await Svc.RedeemSigninLinkAsync("not a token", "agent-s1", Ctx, Ct));
        _host.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.Null(await Svc.RedeemSigninLinkAsync(token, "agent-s1", Ctx, Ct));
        Assert.Equal(1L, await _host.Hub.ScalarAsync("SELECT count(*) FROM log_Change WHERE Entity = 'signin-link'"));
    }

    [Fact]
    public async Task Consume_Twice_SecondFalse()
    {
        var token = (await Svc.IssueEnrollTokenAsync(TimeSpan.FromMinutes(10), Ctx, Ct)).Token;
        Assert.True(await Svc.RegisterWithTokenAsync(token, SiteTestHost.Passkey(1), Rp, Ctx, Ct));
        Assert.False(await Svc.RegisterWithTokenAsync(token, SiteTestHost.Passkey(2), Rp, Ctx, Ct));
        Assert.Single(await Svc.PasskeysAsync(Ct));
    }

    [Fact]
    public async Task Consume_AfterExpiry_False()
    {
        var token = (await Svc.IssueEnrollTokenAsync(TimeSpan.FromMinutes(10), Ctx, Ct)).Token;
        _host.Time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromMilliseconds(1));
        Assert.False(await Svc.RegisterWithTokenAsync(token, SiteTestHost.Passkey(1), Rp, Ctx, Ct));
        Assert.Empty(await Svc.PasskeysAsync(Ct));
    }

    [Fact]
    public async Task Consume_AtExactExpiry_False()
    {
        var link = await Svc.IssueEnrollTokenAsync(TimeSpan.FromMinutes(10), Ctx, Ct);
        var token = link.Token;
        Assert.Equal(link.ExpiresAt, await Svc.EnrollTokenLiveUntilAsync(token, Ct));
        _host.Time.Advance(TimeSpan.FromMinutes(10));
        Assert.Null(await Svc.EnrollTokenLiveUntilAsync(token, Ct));
        Assert.False(await Svc.RegisterWithTokenAsync(token, SiteTestHost.Passkey(1), Rp, Ctx, Ct));
        Assert.Empty(await Svc.PasskeysAsync(Ct));
    }

    [Fact]
    public async Task Consume_ExistingCredential_FalseInAnyState()
    {
        var counted = new UserPasskeyInfo(SiteTestHost.Passkey(1).CredentialId, [1, 2, 3, 4], DateTimeOffset.UnixEpoch,
            7,
            ["internal"], true, true, false, [], []);
        await Svc.AddOrUpdatePasskeyAsync(counted, Rp, Ctx, Ct);
        await Svc.AddOrUpdatePasskeyAsync(SiteTestHost.Passkey(2), Rp, Ctx, Ct);
        await Svc.AddOrUpdatePasskeyAsync(SiteTestHost.Passkey(3), Rp, Ctx, Ct);
        await Svc.RemovePasskeyAsync(SiteTestHost.Passkey(3).CredentialId, Ctx, Ct);
        var token = (await Svc.IssueEnrollTokenAsync(TimeSpan.FromMinutes(10), Ctx, Ct)).Token;

        Assert.False(await Svc.RegisterWithTokenAsync(token, SiteTestHost.Passkey(1), Rp, Ctx,
            Ct));
        Assert.False(await Svc.RegisterWithTokenAsync(token, SiteTestHost.Passkey(3), Rp, Ctx, Ct));

        Assert.NotNull(await Svc.EnrollTokenLiveUntilAsync(token, Ct));
        Assert.Equal(7u,
            (await Svc.PasskeysAsync(Ct)).Single(p => p.Info.CredentialId.SequenceEqual(counted.CredentialId)).Info
            .SignCount);
        Assert.Equal(2, (await Svc.PasskeysAsync(Ct)).Count);
        await Svc.AddOrUpdatePasskeyAsync(SiteTestHost.Passkey(1), Rp, Ctx, Ct);
        Assert.Equal(7u,
            (await Svc.PasskeysAsync(Ct)).Single(p => p.Info.CredentialId.SequenceEqual(counted.CredentialId)).Info
            .SignCount);
    }

    [Fact]
    public async Task RemoveLastPasskeyOfHostName_Refused()
    {
        await Svc.AddOrUpdatePasskeyAsync(SiteTestHost.Passkey(1), Rp, Ctx, Ct);
        await Svc.AddOrUpdatePasskeyAsync(SiteTestHost.Passkey(2), "hub.example", Ctx, Ct);
        await Svc.AddOrUpdatePasskeyAsync(SiteTestHost.Passkey(3), "hub.example", Ctx, Ct);
        var refused = await Assert.ThrowsAsync<RefusedException>(() =>
            Svc.RemovePasskeyAsync(SiteTestHost.Passkey(1).CredentialId, Ctx, Ct));
        Assert.Contains("aghub site enroll", refused.Message, StringComparison.Ordinal);
        await Svc.RemovePasskeyAsync(SiteTestHost.Passkey(2).CredentialId, Ctx, Ct);
        Assert.Equal(["localhost", "hub.example"], (await Svc.PasskeysAsync(Ct)).Select(p => p.RpId),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task UpdateUserOrRemovePasskey_Missing_SaysNotFound()
    {
        var user = await Assert.ThrowsAsync<NotFoundException>(() =>
            Svc.UpdateUserAsync(new SiteUser { Id = SiteUser.TheId }, Ctx, Ct));
        var passkey = await Assert.ThrowsAsync<NotFoundException>(() =>
            Svc.RemovePasskeyAsync(SiteTestHost.Passkey(9).CredentialId, Ctx, Ct));
        Assert.Equal(("site user not found", "passkey not found"), (user.Message, passkey.Message));
    }

    [Fact]
    public async Task Consume_JustBeforeExpiry_True()
    {
        var token = (await Svc.IssueEnrollTokenAsync(TimeSpan.FromMinutes(10), Ctx, Ct)).Token;
        _host.Time.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromMilliseconds(1));
        Assert.True(await Svc.RegisterWithTokenAsync(token, SiteTestHost.Passkey(1), Rp, Ctx, Ct));
    }

    [Fact]
    public async Task TokenLive_UntilUsedOrExpired()
    {
        var used = (await Svc.IssueEnrollTokenAsync(TimeSpan.FromMinutes(10), Ctx, Ct)).Token;
        var link = await Svc.IssueEnrollTokenAsync(TimeSpan.FromMinutes(10), Ctx, Ct);
        Assert.Equal(_host.Time.GetUtcNow() + TimeSpan.FromMinutes(10), link.ExpiresAt);
        Assert.NotNull(await Svc.EnrollTokenLiveUntilAsync(used, Ct));
        Assert.True(await Svc.RegisterWithTokenAsync(used, SiteTestHost.Passkey(1), Rp, Ctx, Ct));
        Assert.Null(await Svc.EnrollTokenLiveUntilAsync(used, Ct));
        Assert.NotNull(await Svc.EnrollTokenLiveUntilAsync(link.Token, Ct));
        _host.Time.Advance(TimeSpan.FromMinutes(10));
        Assert.Null(await Svc.EnrollTokenLiveUntilAsync(link.Token, Ct));
        Assert.Null(await Svc.EnrollTokenLiveUntilAsync("not a token", Ct));
    }

    [Fact]
    public async Task Consume_UnknownToken_False()
    {
        Assert.False(await Svc.RegisterWithTokenAsync("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
            SiteTestHost.Passkey(1), Rp, Ctx, Ct));
        Assert.False(await Svc.RegisterWithTokenAsync("not base64url!", SiteTestHost.Passkey(1), Rp, Ctx, Ct));
        Assert.Empty(await Svc.PasskeysAsync(Ct));
    }

    [Fact]
    public async Task RemoveLastPasskey_Refused()
    {
        await Svc.AddOrUpdatePasskeyAsync(SiteTestHost.Passkey(1), Rp, Ctx, Ct);
        await Assert.ThrowsAsync<RefusedException>(() =>
            Svc.RemovePasskeyAsync(SiteTestHost.Passkey(1).CredentialId, Ctx, Ct));
        await Svc.AddOrUpdatePasskeyAsync(SiteTestHost.Passkey(2), Rp, Ctx, Ct);
        await Svc.RemovePasskeyAsync(SiteTestHost.Passkey(1).CredentialId, Ctx, Ct);
        Assert.Single(await Svc.PasskeysAsync(Ct));
    }

    [Fact]
    public async Task ChangeLog_ReplaysTheSiteTables()
    {
        await Svc.EnsureUserAsync(Ctx, Ct);
        var token = (await Svc.IssueEnrollTokenAsync(TimeSpan.FromMinutes(10), Ctx, Ct)).Token;
        await Svc.RegisterWithTokenAsync(token, SiteTestHost.Passkey(1), Rp, Ctx, Ct);
        await Svc.AddOrUpdatePasskeyAsync(SiteTestHost.Passkey(2), Rp, Ctx, Ct);
        await Svc.AddOrUpdatePasskeyAsync(SiteTestHost.Passkey(2), Rp, Ctx, Ct);
        await Svc.RemovePasskeyAsync(SiteTestHost.Passkey(1).CredentialId, Ctx, Ct);
        await Svc.RedeemSigninLinkAsync((await Svc.IssueSigninLinkAsync(15, null, Ctx, Ct)).Token, "agent-s1", Ctx, Ct);

        await using var conn = HubDb.Open(_host.Hub.Options, true);
        await using var tx = conn.BeginTransaction(true);
        using var model = new SiteDbContext(new DbContextOptionsBuilder<SiteDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        var tables = LogVerifier.LoggedTables(model);
        Assert.Equal(4, tables.Count); // user, passkey, enrol token, sign-in link (its secret is not logged)
        Assert.Empty(await LogVerifier.VerifyAsync(conn, tables, Ct));
    }

    [Fact]
    public async Task RemovedPasskey_UpdateRefused()
    {
        await Svc.AddOrUpdatePasskeyAsync(SiteTestHost.Passkey(1), Rp, Ctx, Ct);
        await Svc.AddOrUpdatePasskeyAsync(SiteTestHost.Passkey(2), Rp, Ctx, Ct);
        await Svc.RemovePasskeyAsync(SiteTestHost.Passkey(1).CredentialId, Ctx, Ct);
        await Assert.ThrowsAsync<RefusedException>(() =>
            Svc.AddOrUpdatePasskeyAsync(SiteTestHost.Passkey(1), Rp, Ctx, Ct));
        Assert.Single(await Svc.PasskeysAsync(Ct));
    }
}