namespace AgentsHub.Memory;

/// <summary>Which facts a search sees: personal only, a project's by its rule, or one named organisation's. A work fact is never seen without either.</summary>
public sealed record OrgScope
{
    private OrgScope(long? projectId, long? orgId, bool every = false)
    {
        (ProjectId, OrgId, Every) = (projectId, orgId, every);
    }

    public long? ProjectId { get; }
    public long? OrgId { get; }

    public bool Every { get; }

    public static OrgScope PersonalOnly { get; } = new(null, null);

    /// <summary>For the hub's own jobs only, never a request over the pipe.</summary>
    public static OrgScope EveryOrganisation { get; } = new(null, null, true);

    public static OrgScope Project(long projectId)
    {
        return new OrgScope(projectId, null);
    }

    public static OrgScope Organisation(long orgId)
    {
        return new OrgScope(null, orgId);
    }

    public static OrgScope ForProject(long? projectId)
    {
        return projectId is { } id ? Project(id) : PersonalOnly;
    }
}
