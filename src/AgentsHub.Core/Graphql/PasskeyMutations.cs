using System.Buffers.Text;
using System.Security.Claims;
using AgentsHub.Site;
using AgentsHub.Storage;
using HotChocolate;
using HotChocolate.Types;
using HotChocolate.Types.Relay;

namespace AgentsHub.Core.Graphql;

/// <summary>The passkey mutations (D118, D119).</summary>
[ExtendObjectType(OperationTypeNames.Mutation)]
public sealed class PasskeyMutations
{
    /// <summary>The step-up action a removal needs; its subject is the passkey's credential id.</summary>
    public const string RemoveAction = StepUpGrants.RemovePasskeyAction;

    /// <summary>
    ///     Removes a passkey after a fresh step-up for it in this session (D118, else STEP_UP_REQUIRED); never the last
    ///     of a host name (D119).
    /// </summary>
    public async Task<RemovedPasskey> RemovePasskeyAsync([ID("Passkey")] string id, string grant, ClaimsPrincipal user,
        [Service] IStepUpGrants grants,
        [Service] ISiteService site, [Service] ISiteChangeContext changes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(grants);
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(changes);
        if (SiteHosting.Session(user) is not { } session || !Base64Url.IsValid(id))
            throw StepUpRequired();
        var credentialId = Base64Url.DecodeFromChars(id);
        // the grant is spent last, only on a removal that will happen
        var live = await site.PasskeysAsync(ct).ConfigureAwait(false);
        var removed = live.FirstOrDefault(p => p.Info.CredentialId.AsSpan().SequenceEqual(credentialId)) ??
                      throw NotFoundException.Of("passkey");
        if (live.Count(p => string.Equals(p.RpId, removed.RpId, StringComparison.Ordinal)) < 2)
            throw LastOfHostname(removed.RpId);
        if (!grants.Consume(grant, RemoveAction, id, session))
            throw StepUpRequired();
        try
        {
            await site.RemovePasskeyAsync(credentialId, changes.Current, ct).ConfigureAwait(false);
        }
        catch (RefusedException)
        {
            // the service refuses only the last passkey of its host name (a removal raced this one): the site names the recovery
            throw LastOfHostname(removed.RpId);
        }

        return new RemovedPasskey(removed.Name, removed.RpId,
            string.Equals(SiteHosting.Credential(user), id, StringComparison.Ordinal));
    }

    private static GraphQLException StepUpRequired()
    {
        return new GraphQLException(ErrorBuilder.New().SetMessage("Confirm with a passkey first.")
            .SetCode("STEP_UP_REQUIRED").Build());
    }

    private static RefusedException LastOfHostname(string rpId)
    {
        return new RefusedException(
            $"Add another passkey for {rpId} first. To recover without one: aghub site enroll in an elevated session.");
    }
}
