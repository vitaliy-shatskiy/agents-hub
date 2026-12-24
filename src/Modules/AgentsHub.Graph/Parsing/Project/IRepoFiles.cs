namespace AgentsHub.Graph.Parsing.Project;

/// <summary>
/// A repository's files as version control shows them, ignored ones left out. A port, since a hub module starts no
/// process; without one the catalog walks the tree.
/// </summary>
public interface IRepoFiles
{
    /// <summary>
    /// The files under root. Null when root is not the top of a work tree. A failed listing throws
    /// InvalidOperationException, and the catalog walks instead.
    /// </summary>
    RepoListing? List(string root);
}