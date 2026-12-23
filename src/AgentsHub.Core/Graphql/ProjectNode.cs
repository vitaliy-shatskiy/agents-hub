using AgentsHub.Ubt;
using HotChocolate;
using HotChocolate.Resolvers;
using HotChocolate.Types.Relay;

namespace AgentsHub.Core.Graphql;

/// <summary>A project, a Relay node identified by its key.</summary>
[Node]
[GraphQLName("Project")]
public sealed class ProjectNode(ProjectView view)
{
    /// <summary>The project's key; the node id is built from it.</summary>
    public string Id => view.Key;

    public string Key => view.Key;
    public string Name => view.Name;

    internal ProjectView View => view;

    /// <summary>The badge and tint slot, 1 to 8; none for an unconfirmed project.</summary>
    public int? ColourSlot => view.ColourSlot;

    /// <summary>The owner created or confirmed it.</summary>
    public bool Confirmed => view.Confirmed;

    /// <summary>The project's organisation is a work one.</summary>
    public Task<bool> GetWorkAsync(IResolverContext context, CancellationToken ct)
    {
        return TaskScopes.Of(context).IsWorkAsync(view.OrgId, ct);
    }

    /// <summary>When it was created: its creation row's time, else its oldest log row's; null when it has no log row at all.</summary>
    public async Task<DateTimeOffset?> GetCreatedAtAsync(ProjectCreationLoader loader, CancellationToken ct)
    {
        return (await CreationAsync(loader, ct).ConfigureAwait(false))?.At;
    }

    /// <summary>Who created it, from its creation log row; null when it has none (seeded before the log).</summary>
    public async Task<Provenance?> GetCreatedByAsync(ProjectCreationLoader loader, CancellationToken ct)
    {
        return (await CreationAsync(loader, ct).ConfigureAwait(false))?.By;
    }

    private Task<ProjectCreation?> CreationAsync(ProjectCreationLoader loader, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(loader);
        return loader.LoadAsync(view.Id, ct);
    }

    [NodeResolver]
    public static async Task<ProjectNode?> GetAsync(string id, [Service] IUbtService ubt, CancellationToken ct)
    {
        return (await ubt.ProjectsAsync(ct).ConfigureAwait(false)).FirstOrDefault(p =>
            string.Equals(p.Key, id, StringComparison.Ordinal)) is { } p
            ? new ProjectNode(p)
            : null;
    }
}
