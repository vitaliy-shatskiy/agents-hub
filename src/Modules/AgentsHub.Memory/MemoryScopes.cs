namespace AgentsHub.Memory;

/// <summary>Which memory directories a scope sees.</summary>
public static class MemoryScopes
{
    /// <summary>A named organisation sees its own; any other scope the personal ones, and a project also its own and its organisation's.</summary>
    /// <param name="personalOrgs">The organisations classed personal now.</param>
    /// <param name="projectOrgId">The scope's project's organisation; null without a project.</param>
    public static bool DirectorySeen(OrgScope scope, long directoryOrgId, long? directoryProjectId,
        IReadOnlySet<long> personalOrgs, long? projectOrgId)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(personalOrgs);
        if (scope.Every)
            return true;
        return scope.OrgId is { } named
            ? directoryOrgId == named
            : personalOrgs.Contains(directoryOrgId)
              || (scope.ProjectId is { } project && (directoryProjectId == project ||
                                                     (directoryProjectId is null && directoryOrgId == projectOrgId)));
    }
}