using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types;
using HotChocolate.Types.Relay;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     A memory directory, a Relay node over the key of its path: one id for a configured root not yet imported and for
///     the hub's directory of that path. Step-up targets are built here; the client sends them verbatim.
/// </summary>
[Node]
[GraphQLName("MemoryDirectory")]
public sealed class MemoryDirectoryNode(DirectoryRow row)
{
    internal DirectoryRow Row => row;

    public string Id => row.Key;
    public string Key => row.Key;
    public string Path => row.Path;
    public string? RealPath => row.RealPath;
    public string OrgName => row.OrgName;
    public bool Work => row.Work;

    /// <summary>A directory of no project: every project of its organisation reads it.</summary>
    public bool NoProject => row.ProjectId is null;

    public int Cards => row.Cards;
    public int Facts => row.Facts;
    public SiteDirectoryState State => row.State;
    public DateTimeOffset? FlippedAt => row.FlippedAt;
    public int ConfigOrder => row.ConfigOrder;

    /// <summary>Every row: an import reads a configured root again (a hub directory no root names is refused by the import).</summary>
    public StepUpTarget ImportStepUp => new(OwnerActions.ImportDirectory, row.Key);

    /// <summary>Only where a switch can act: an imported directory in the shadow phase (or switching now); null otherwise.</summary>
    public StepUpTarget? SwitchStepUp => row.State is SiteDirectoryState.Shadow or SiteDirectoryState.Switching
        ? new StepUpTarget(OwnerActions.SwitchDirectory, row.Key)
        : null;

    /// <summary>Only where a switch back can act: a switched directory; null otherwise.</summary>
    public StepUpTarget? SwitchBackStepUp => row.State == SiteDirectoryState.Switched
        ? new StepUpTarget(OwnerActions.SwitchBackDirectory, row.Key)
        : null;

    public async Task<ProjectNode?> GetProjectAsync(IResolverContext context, CancellationToken ct)
    {
        return row.ProjectId is { } id &&
               (await TaskScopes.Of(context).ProjectsAsync(ct).ConfigureAwait(false)).FirstOrDefault(p => p.Id == id) is
               { } p
            ? new ProjectNode(p)
            : null;
    }

    /// <summary>
    ///     The projects whose sessions read it: its project, or - a directory of no project - every project of its
    ///     organisation.
    /// </summary>
    public async Task<IReadOnlyList<ProjectNode>> GetShownByAsync(IResolverContext context, CancellationToken ct)
    {
        return
        [
            .. (await TaskScopes.Of(context).ProjectsAsync(ct).ConfigureAwait(false))
            .Where(p => row.ProjectId is { } id ? p.Id == id : p.OrgId == row.OrgId).Select(p => new ProjectNode(p))
        ];
    }

    [NodeResolver]
    public static async Task<MemoryDirectoryNode?> GetAsync(string id, IResolverContext context, CancellationToken ct)
    {
        return (await DirectoryRows.ReadAsync(context, ct).ConfigureAwait(false)).FirstOrDefault(r =>
            string.Equals(r.Key, id, StringComparison.Ordinal)) is { } r
            ? new MemoryDirectoryNode(r)
            : null;
    }
}
