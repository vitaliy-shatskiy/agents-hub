namespace AgentsHub.Architecture.Tests;

/// <summary>Every project under <c>src</c> and the AgentsHub projects its code may use. A new edge is a design decision: add it here in the same change.</summary>
public static class DeclaredDependencies
{
    private const string Contracts = "AgentsHub.Contracts";
    private const string Paths = "AgentsHub.Paths";
    private const string Formats = "AgentsHub.Formats";
    private const string Storage = "AgentsHub.Storage";
    private const string Hooks = "AgentsHub.Hooks";
    private const string Scheduling = "AgentsHub.Scheduling";
    private const string Ubt = "AgentsHub.Ubt";
    private const string Graph = "AgentsHub.Graph";
    private const string Memory = "AgentsHub.Memory";
    private const string Search = "AgentsHub.Search";
    private const string Atlas = "AgentsHub.Atlas";
    private const string Sessions = "AgentsHub.Sessions";
    private const string Site = "AgentsHub.Site";
    private const string Install = "AgentsHub.Install";

    /// <summary>Project, its assembly name (Cli and HookExe set their own) and the projects it may use.</summary>
    public static readonly IReadOnlyList<ProjectRow> Rows =
    [
        new(Contracts, Contracts, []),
        new(Paths, Paths, []),
        new(Formats, Formats, []),
        new(Storage, Storage, []),
        new(Scheduling, Scheduling, [Storage]),
        new(Ubt, Ubt, [Storage]),
        new(Site, Site, [Storage]),
        new(Graph, Graph, [Storage, Scheduling, Ubt]),
        new(Atlas, Atlas, [Formats, Storage, Scheduling, Ubt, Graph]),
        new(Memory, Memory, [Formats, Storage, Scheduling, Ubt, Graph, Paths]),
        new(Search, Search, [Storage, Scheduling, Ubt, Graph, Memory]),
        new(Sessions, Sessions, [Formats, Storage, Scheduling, Ubt, Memory, Contracts]),
        new(Hooks, Hooks, [Contracts, Paths]),
        new(Install, Install, [Contracts, Paths, Hooks, Storage]),
        new("AgentsHub.HookExe", "aghub-hook", [Contracts, Hooks]),
        new("AgentsHub.Cli", "aghub", [Contracts, Formats, Hooks, Ubt, Graph, Atlas, Paths, Install]),
        new("AgentsHub.Worker.Indexer", "AgentsHub.Worker.Indexer", [Contracts, Search]),
        new("AgentsHub.Core", "AgentsHub.Core",
            [Contracts, Paths, Storage, Scheduling, Ubt, Site, Graph, Atlas, Memory, Search, Sessions]),
    ];

    public static ProjectRow Row(string project)
    {
        return Rows.Single(r => string.Equals(r.Project, project, StringComparison.Ordinal));
    }

    public static TheoryData<string> Projects()
    {
        return [.. Rows.Select(r => r.Project)];
    }
}
