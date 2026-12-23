using AgentsHub.Memory.Domain;

namespace AgentsHub.Memory;

/// <summary>Which memory directories a site scope owns (architecture 8.1, D108).</summary>
/// <remarks>
/// A project owns its own and its organisation's project-less directories; a named organisation all of its own; otherwise the
/// personal ones. A project also sees a personal directory's <c>user</c> and <c>feedback</c> cards.
/// </remarks>
public static class SiteScope
{
    /// <param name="personalOrgs">The organisations classed personal now.</param>
    /// <param name="projectOrgId">The scope's project's organisation; null without a project.</param>
    public static bool OwnsDirectory(OrgScope scope, long directoryOrgId, long? directoryProjectId,
        IReadOnlySet<long> personalOrgs, long? projectOrgId)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(personalOrgs);
        if (scope.Every)
            return true;
        if (scope.ProjectId is { } project)
            return directoryProjectId == project || (directoryProjectId is null && directoryOrgId == projectOrgId);
        return scope.OrgId is { } named ? directoryOrgId == named : personalOrgs.Contains(directoryOrgId);
    }

    /// <summary>True when this directory, for this card type, is in the scope.</summary>
    public static bool OwnsCardIn(OrgScope scope, long directoryOrgId, long? directoryProjectId, FactType? cardType,
        IReadOnlySet<long> personalOrgs,
        long? projectOrgId)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(personalOrgs);
        return OwnsDirectory(scope, directoryOrgId, directoryProjectId, personalOrgs, projectOrgId)
               || (scope.ProjectId is not null && personalOrgs.Contains(directoryOrgId) &&
                   cardType is FactType.User or FactType.Feedback);
    }
}