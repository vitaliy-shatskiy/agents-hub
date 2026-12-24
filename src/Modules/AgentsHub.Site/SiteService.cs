using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using AgentsHub.Site.Domain;
using AgentsHub.Site.Persistence;
using AgentsHub.Storage;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Site;

public sealed class SiteService : ISiteService
{
    private const string DefaultUserName = "owner";
    private readonly HubReader _reader;
    private readonly TimeProvider _time;

    private readonly HubWriter _writer;

    // Liveness reads use this clock; inside a write the writer's own clock decides.
    public SiteService(HubWriter writer, HubReader reader, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(writer);
        _writer = writer;
        _reader = reader;
        _time = time;
        writer.Register<SiteDbContext>(o => new SiteDbContext(o));
    }

    public Task<SiteUserView> EnsureUserAsync(ChangeContext ctx, CancellationToken ct)
    {
        return WriteAsync(ctx, async (db, _, c) =>
        {
            var user = await db.Users.SingleOrDefaultAsync(c).ConfigureAwait(false);
            if (user is null)
            {
                user = new SiteUser
                {
                    Id = SiteUser.TheId, Name = DefaultUserName,
                    UserHandle = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32))
                };
                db.Users.Add(user);
                db.Stamps.Add(new SiteUserStamp { Id = SiteUser.TheId, Stamp = NewStamp() });
                await db.SaveChangesAsync(c).ConfigureAwait(false);
            }

            return new SiteUserView(user.Id, user.Name, user.UserHandle);
        }, ct);
    }

    public Task<SiteUser?> UserAsync(CancellationToken ct)
    {
        return _reader.ReadAsync<SiteDbContext, SiteUser?>(async (db, c) =>
        {
            var user = await db.Users.SingleOrDefaultAsync(c).ConfigureAwait(false);
            if (user is not null)
                user.SecurityStamp = await db.Stamps.Where(s => s.Id == user.Id).Select(s => s.Stamp).SingleAsync(c)
                    .ConfigureAwait(false);
            return user;
        }, ct);
    }

    public event EventHandler? StampRotated;

    public async Task UpdateUserAsync(SiteUser user, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        var rotated = await WriteAsync(ctx, async (db, _, c) =>
        {
            var row = await db.Users.SingleOrDefaultAsync(u => u.Id == user.Id, c).ConfigureAwait(false) ??
                      throw NotFoundException.Of("site user");
            var stamp = await db.Stamps.SingleAsync(s => s.Id == user.Id, c).ConfigureAwait(false);
            // the caller's copy: a write made since it was read wins, nothing is overwritten; the revision moves even when only the
            // unlogged stamp changes, so a stale stamp write conflicts too
            var revision = db.Entry(row).Property(u => u.Revision);
            revision.OriginalValue = user.Revision;
            revision.IsModified = true;
            row.Name = user.Name;
            var changed = !string.Equals(stamp.Stamp, user.SecurityStamp, StringComparison.Ordinal);
            stamp.Stamp = user.SecurityStamp;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            user.Revision = row.Revision;
            return changed;
        }, ct).ConfigureAwait(false);
        // after the commit: whoever asks the store from here on reads the new stamp
        if (rotated)
            StampRotated?.Invoke(this, EventArgs.Empty);
    }

    public Task<EnrollLink> IssueEnrollTokenAsync(TimeSpan ttl, ChangeContext ctx, CancellationToken ct)
    {
        var token = RandomNumberGenerator.GetBytes(32);
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var row = new EnrollToken { TokenHash = SHA256.HashData(token), ExpiresAt = now + ttl };
            db.EnrollTokens.Add(row);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return new EnrollLink(Base64Url.EncodeToString(token), row.ExpiresAt);
        }, ct);
    }

    public async Task<DateTimeOffset?> EnrollTokenLiveUntilAsync(string token, CancellationToken ct)
    {
        if (Hash(token) is not { } hash)
            return null;
        var now = _time.GetUtcNow();
        return await _reader.ReadAsync<SiteDbContext, DateTimeOffset?>((db, c) =>
            db.EnrollTokens.Where(t => t.TokenHash == hash && t.UsedAt == null && t.ExpiresAt > now)
                .Select(t => (DateTimeOffset?)t.ExpiresAt)
                .FirstOrDefaultAsync(c), ct).ConfigureAwait(false);
    }

    public Task<bool> RegisterWithTokenAsync(string token, UserPasskeyInfo passkey, string rpId, ChangeContext ctx,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(passkey);
        if (Hash(token) is not { } hash)
            return Task.FromResult(false);
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var row = await db.EnrollTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, c).ConfigureAwait(false);
            // a credential id stored in any state is never enrolled again: neither its sign count nor a removal is overwritten
            if (!Live(row, now) || await db.Passkeys.AnyAsync(x => x.CredentialId == passkey.CredentialId, c)
                    .ConfigureAwait(false))
                return false;
            row.UsedAt = now;
            db.Passkeys.Add(NewPasskey(passkey, rpId, now));
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return true;
        }, ct);
    }

    public Task<SigninLinkIssued> IssueSigninLinkAsync(int minutes, string? agent, ChangeContext ctx,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        // the cap is this service's own rule, whatever the caller checked: no link outlives it
        if (minutes is < 1 or > SigninLink.MaxMinutes)
            throw new RefusedException(
                $"a read-only sign-in link lives 1 to {SigninLink.MaxMinutes} minutes, not {minutes}");
        var token = RandomNumberGenerator.GetBytes(32);
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var link = new SigninLink
            {
                Minutes = minutes, ExpiresAt = now + TimeSpan.FromMinutes(minutes), Agent = Capped(agent),
                AgentSession = Capped(ctx.Session), MadeBy = ctx.Agent
            };
            db.SigninLinks.Add(link);
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            db.SigninLinkSecrets.Add(new SigninLinkSecret { Id = link.Id, TokenHash = SHA256.HashData(token) });
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return new SigninLinkIssued(Base64Url.EncodeToString(token), link.ExpiresAt, minutes);
        }, ct);
    }

    public async Task<DateTimeOffset?> SigninLinkLiveUntilAsync(string token, CancellationToken ct)
    {
        if (Hash(token) is not { } hash)
            return null;
        var now = _time.GetUtcNow();
        return await _reader.ReadAsync<SiteDbContext, DateTimeOffset?>(async (db, c) =>
        {
            var id = await db.SigninLinkSecrets.Where(s => s.TokenHash == hash).Select(s => (long?)s.Id)
                .FirstOrDefaultAsync(c).ConfigureAwait(false);
            return id is null
                ? null
                : await db.SigninLinks.Where(l => l.Id == id && l.UsedAt == null && l.ExpiresAt > now)
                    .Select(l => (DateTimeOffset?)l.ExpiresAt)
                    .FirstOrDefaultAsync(c).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<DateTimeOffset?> SigninSessionLiveUntilAsync(string session, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        return await _reader.ReadAsync<SiteDbContext, DateTimeOffset?>((db, c) =>
            db.SigninLinks.Where(l => l.Session == session && l.EndedAt == null && l.SessionUntil > now)
                .Select(l => l.SessionUntil)
                .FirstOrDefaultAsync(c), ct).ConfigureAwait(false);
    }

    public async Task<SigninSessionView?> SigninSessionAsync(string session, CancellationToken ct)
    {
        var link = await _reader.ReadAsync<SiteDbContext, SigninLink?>((db, c) =>
            db.SigninLinks.AsNoTracking().Where(l => l.Session == session && l.SessionUntil != null)
                .FirstOrDefaultAsync(c), ct).ConfigureAwait(false);
        // the mint wrote ExpiresAt = its instant + Minutes, so the instant needs no column of its own; SessionUntil is set by the redeem the query asks for
        return link is null
            ? null
            : new SigninSessionView(link.Agent, link.AgentSession, link.ExpiresAt - TimeSpan.FromMinutes(link.Minutes),
                link.MadeBy, link.SessionUntil!.Value);
    }

    public Task<bool> EndSigninSessionAsync(string session, ChangeContext ctx, CancellationToken ct)
    {
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var link = await db.SigninLinks.FirstOrDefaultAsync(l => l.Session == session && l.EndedAt == null, c)
                .ConfigureAwait(false);
            if (link is null)
                return false;
            link.EndedAt = now;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return true;
        }, ct);
    }

    public Task<DateTimeOffset?> RedeemSigninLinkAsync(string token, string session, ChangeContext ctx,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(session);
        if (Hash(token) is not { } hash)
            return Task.FromResult<DateTimeOffset?>(null);
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var secret = await db.SigninLinkSecrets.SingleOrDefaultAsync(s => s.TokenHash == hash, c)
                .ConfigureAwait(false);
            var link = secret is null
                ? null
                : await db.SigninLinks.SingleOrDefaultAsync(l => l.Id == secret.Id, c).ConfigureAwait(false);
            if (link is null || link.UsedAt is not null || link.ExpiresAt <= now)
                return null;
            link.UsedAt = now;
            link.Session = session;
            link.SessionUntil = link.ExpiresAt; // the session ends with the link: nothing of one mint works past it
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return link.SessionUntil;
        }, ct);
    }

    public Task<IReadOnlyList<PasskeyView>> PasskeysAsync(CancellationToken ct)
    {
        return _reader.ReadAsync<SiteDbContext, IReadOnlyList<PasskeyView>>(async (db, c) =>
        [
            .. (await db.Passkeys.Where(p => !p.IsRemoved).OrderBy(p => p.Id).ToListAsync(c).ConfigureAwait(false))
            .Select(View)
        ], ct);
    }

    public Task AddOrUpdatePasskeyAsync(UserPasskeyInfo passkey, string rpId, ChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(passkey);
        return WriteAsync(ctx, async (db, now, c) =>
        {
            var row = await db.Passkeys.SingleOrDefaultAsync(x => x.CredentialId == passkey.CredentialId, c)
                .ConfigureAwait(false);
            if (row is null)
            {
                db.Passkeys.Add(NewPasskey(passkey, rpId, now));
            }
            else if (row.IsRemoved)
            {
                throw new RefusedException("this passkey was removed from the site");
            }
            else
            {
                // an update is a use: a sign-in moves the sign count, and never back
                row.LastUsedAt = now;
                row.SignCount = Math.Max(row.SignCount, passkey.SignCount);
                Flags(row, passkey);
            }

            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 0;
        }, ct);
    }

    public Task RemovePasskeyAsync(byte[] credentialId, ChangeContext ctx, CancellationToken ct)
    {
        return WriteAsync(ctx, async (db, _, c) =>
        {
            var live = await db.Passkeys.Where(p => !p.IsRemoved).ToListAsync(c).ConfigureAwait(false);
            var row = live.SingleOrDefault(p => p.CredentialId.AsSpan().SequenceEqual(credentialId)) ??
                      throw NotFoundException.Of("passkey");
            if (live.Count(p => p.RpId == row.RpId) == 1)
                throw new RefusedException(
                    $"the last passkey of {row.RpId} cannot be removed from the site: aghub site enroll in an elevated terminal adds another");
            row.IsRemoved = true;
            await db.SaveChangesAsync(c).ConfigureAwait(false);
            return 0;
        }, ct);
    }

    /// <summary>Cuts by text element, so a surrogate pair or a combining sequence is never split.</summary>
    private static string? Capped(string? text)
    {
        if (text is null || text.Length <= SigninLink.MaxProvenance)
            return text;
        var elements = new StringInfo(text);
        return elements.LengthInTextElements <= SigninLink.MaxProvenance
            ? text
            : elements.SubstringByTextElements(0, SigninLink.MaxProvenance);
    }

    private static SitePasskey NewPasskey(UserPasskeyInfo p, string rpId, DateTimeOffset now)
    {
        var row = new SitePasskey
        {
            CredentialId = p.CredentialId, PublicKey = p.PublicKey, RpId = rpId, CreatedAt = now,
            IsBackupEligible = p.IsBackupEligible, SignCount = p.SignCount
        };
        Flags(row, p);
        return row;
    }

    private static void Flags(SitePasskey row, UserPasskeyInfo p)
    {
        row.Transports = p.Transports is { Length: > 0 } t ? string.Join(',', t) : null;
        row.IsUserVerified = p.IsUserVerified;
        row.IsBackedUp = p.IsBackedUp;
        row.Name = p.Name;
    }

    private static PasskeyView View(SitePasskey p)
    {
        return new PasskeyView(p.Name, p.RpId, p.CreatedAt, p.LastUsedAt,
            new UserPasskeyInfo(p.CredentialId, p.PublicKey, p.CreatedAt, (uint)p.SignCount, p.Transports?.Split(','),
                p.IsUserVerified,
                p.IsBackupEligible, p.IsBackedUp, [], [])
            { Name = p.Name });
    }

    /// <summary>SHA-256 of the token; null for a text that is no token. Lookup by hash compares no secret, so timing leaks nothing.</summary>
    private static byte[]? Hash(string token)
    {
        return Base64Url.IsValid(token, out var length) && length == 32
            ? SHA256.HashData(Base64Url.DecodeFromChars(token))
            : null;
    }

    private static bool Live([NotNullWhen(true)] EnrollToken? token, DateTimeOffset now)
    {
        return token is not null && token.UsedAt is null && token.ExpiresAt > now;
    }

    private static string NewStamp()
    {
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
    }

    private Task<T> WriteAsync<T>(ChangeContext ctx,
        Func<SiteDbContext, DateTimeOffset, CancellationToken, Task<T>> work, CancellationToken ct)
    {
        return _writer.WriteAsync(ctx, (s, c) => work(s.Db<SiteDbContext>(), s.Now, c), ct);
    }
}