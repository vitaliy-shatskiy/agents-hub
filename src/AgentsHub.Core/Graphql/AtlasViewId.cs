using AgentsHub.Atlas;

namespace AgentsHub.Core.Graphql;

/// <summary>The eight Atlas views (D101); one to one with <see cref="AtlasView" /> by name.</summary>
public enum AtlasViewId
{
    Landscape,
    Project,
    Dynamic,
    Deployment,
    DataModel,
    Matrix,
    Decisions,
    Hooks
}
