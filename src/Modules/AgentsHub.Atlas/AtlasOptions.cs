using AgentsHub.Graph.Indexing;
using AgentsHub.Graph.Parsing.Harness;
using AgentsHub.Graph.Parsing.Project;

namespace AgentsHub.Atlas;

/// <summary>
/// What the Atlas indexes (D84-D86). Repos is the one repository list: the Project and Harness options take theirs
/// from it. The hub's own refresh reads no session text: only a push is classified section by section.
/// </summary>
public sealed record AtlasOptions(
    HarnessOptions Harness,
    ProjectOptions Project,
    long HarnessOrgId,
    IReadOnlyList<IndexRoot> Repos,
    IReadOnlyList<string>? ConfigProblems = null,
    IReadOnlySet<string>? ProjectKeys = null);
