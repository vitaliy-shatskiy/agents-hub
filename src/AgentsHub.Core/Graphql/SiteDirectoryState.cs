using HotChocolate;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     A memory directory's state on the site: a configured root the hub has not imported, the shadow phase, a switch
///     running
///     now, switched. "Ready to switch" is not stored: shadow plus an identical comparison.
/// </summary>
[GraphQLName("DirectoryState")]
public enum SiteDirectoryState
{
    NotImported,
    Shadow,
    Switching,
    Switched
}
