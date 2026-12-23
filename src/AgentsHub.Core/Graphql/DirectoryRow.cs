namespace AgentsHub.Core.Graphql;

/// <summary>One row of the switch screen: a configured root, the hub's directory of that path, or both (one key).</summary>
public sealed record DirectoryRow(
    string Key,
    string Path,
    string? RealPath,
    long OrgId,
    string OrgName,
    bool Work,
    long? ProjectId,
    int Cards,
    int Facts,
    SiteDirectoryState State,
    DateTimeOffset? FlippedAt,
    int ConfigOrder);
