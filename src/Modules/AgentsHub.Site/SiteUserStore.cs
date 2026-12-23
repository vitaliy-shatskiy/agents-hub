using AgentsHub.Storage;
using Microsoft.AspNetCore.Identity;

namespace AgentsHub.Site;

/// <summary>Identity's user and passkey store over <see cref="ISiteService"/>: Identity never creates the user; every write goes through the service.</summary>
public sealed class SiteUserStore(ISiteService site, ISiteChangeContext changes)
    : IUserStore<SiteUser>, IUserPasskeyStore<SiteUser>, IUserSecurityStampStore<SiteUser>
{
    public Task AddOrUpdatePasskeyAsync(SiteUser user, UserPasskeyInfo passkey, CancellationToken cancellationToken)
    {
        return site.AddOrUpdatePasskeyAsync(passkey, changes.RpId, changes.Current, cancellationToken);
    }

    public async Task<IList<UserPasskeyInfo>> GetPasskeysAsync(SiteUser user, CancellationToken cancellationToken)
    {
        return [.. (await site.PasskeysAsync(cancellationToken).ConfigureAwait(false)).Select(p => p.Info)];
    }

    public async Task<SiteUser?> FindByPasskeyIdAsync(byte[] credentialId, CancellationToken cancellationToken)
    {
        return await FindLiveAsync(credentialId, cancellationToken).ConfigureAwait(false) is null
            ? null
            : await site.UserAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<UserPasskeyInfo?> FindPasskeyAsync(SiteUser user, byte[] credentialId,
        CancellationToken cancellationToken)
    {
        return FindLiveAsync(credentialId, cancellationToken);
    }

    public Task RemovePasskeyAsync(SiteUser user, byte[] credentialId, CancellationToken cancellationToken)
    {
        return site.RemovePasskeyAsync(credentialId, changes.Current, cancellationToken);
    }

    public Task SetSecurityStampAsync(SiteUser user, string stamp, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        user.SecurityStamp = stamp;
        return Task.CompletedTask;
    }

    public Task<string?> GetSecurityStampAsync(SiteUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        return Task.FromResult<string?>(user.SecurityStamp);
    }

    /// <summary>Identity's user id is the passkeys' WebAuthn user handle.</summary>
    public Task<string> GetUserIdAsync(SiteUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        return Task.FromResult(user.UserHandle);
    }

    public Task<string?> GetUserNameAsync(SiteUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        return Task.FromResult<string?>(user.Name);
    }

    public Task SetUserNameAsync(SiteUser user, string? userName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        user.Name = userName ?? "";
        return Task.CompletedTask;
    }

    /// <summary>One user: there is no normalized index to keep.</summary>
    public Task<string?> GetNormalizedUserNameAsync(SiteUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        return Task.FromResult<string?>(user.Name.ToUpperInvariant());
    }

    public Task SetNormalizedUserNameAsync(SiteUser user, string? normalizedName, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    /// <exception cref="NotSupportedException">Always: the one user is made by <see cref="ISiteService.EnsureUserAsync" />.</exception>
    public Task<IdentityResult> CreateAsync(SiteUser user, CancellationToken cancellationToken)
    {
        throw new NotSupportedException("the site has one user, made by the hub");
    }

    public async Task<IdentityResult> UpdateAsync(SiteUser user, CancellationToken cancellationToken)
    {
        try
        {
            await site.UpdateUserAsync(user, changes.Current, cancellationToken).ConfigureAwait(false);
            return IdentityResult.Success;
        }
        catch (ConcurrencyConflictException)
        {
            return IdentityResult.Failed(new IdentityErrorDescriber().ConcurrencyFailure());
        }
    }

    /// <exception cref="NotSupportedException">Always: the site user is never deleted.</exception>
    public Task<IdentityResult> DeleteAsync(SiteUser user, CancellationToken cancellationToken)
    {
        throw new NotSupportedException("the site user is never deleted");
    }

    public async Task<SiteUser?> FindByIdAsync(string userId, CancellationToken cancellationToken)
    {
        return await site.UserAsync(cancellationToken).ConfigureAwait(false) is { } user &&
               string.Equals(user.UserHandle, userId, StringComparison.Ordinal)
            ? user
            : null;
    }

    public async Task<SiteUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken)
    {
        return await site.UserAsync(cancellationToken).ConfigureAwait(false) is { } user &&
               string.Equals(user.Name, normalizedUserName, StringComparison.OrdinalIgnoreCase)
            ? user
            : null;
    }

    public void Dispose()
    {
    }

    private async Task<UserPasskeyInfo?> FindLiveAsync(byte[] credentialId, CancellationToken ct)
    {
        return (await site.PasskeysAsync(ct).ConfigureAwait(false)).Select(p => p.Info)
            .FirstOrDefault(p => p.CredentialId.AsSpan().SequenceEqual(credentialId));
    }
}