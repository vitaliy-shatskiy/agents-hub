using System.Globalization;
using AgentsHub.Graph;
using AgentsHub.Memory;
using AgentsHub.Memory.Domain;
using AgentsHub.Storage;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     A hub with graph and memory on and projects DM and WK; or one test's world on a <see cref="SharedGraphHub" /> with
///     its own projects and node names.
/// </summary>
internal sealed class GraphHub : IAsyncDisposable
{
    private readonly bool _owned;
    private int _slot;

    internal GraphHub(LiveHubFixture hub, ProjectView cs, ProjectView wk, string suffix, bool owned)
    {
        Hub = hub;
        Cs = cs;
        Wk = wk;
        Suffix = suffix;
        _owned = owned;
    }

    public LiveHubFixture Hub { get; }
    public IGraphService Graph => Hub.App.Services.GetRequiredService<IGraphService>();
    public ProjectView Cs { get; }
    public ProjectView Wk { get; }
    public long Personal => Cs.OrgId;
    public long Work => Wk.OrgId;

    public object WkScope => new { project = Wk.Key };

    /// <summary>Suffix of this world's node keys and slot paths; empty on a hub of its own.</summary>
    public string Suffix { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync()
    {
        return _owned ? Hub.DisposeAsync() : ValueTask.CompletedTask;
    }

    public string Doc(string key)
    {
        return $"doc:{key}{Suffix}";
    }

    public string WkTask(int n)
    {
        return $"task:{Wk.Key}-{n}";
    }

    public static async Task<GraphHub> StartAsync(Action<WebApplicationBuilder>? configure = null)
    {
        var hub = await TaskHub.StartAsync(configure, ["--Graph:Enabled=true", "--Memory:Enabled=true"]);
        var ubt = TaskHub.Ubt(hub);
        await ubt.AddProjectAsync(new NewProject("Acme", DataClass.Work, "WK", "Client work"), ChangeContext.Owner, Ct);
        var projects = await ubt.ProjectsAsync(Ct);
        return new GraphHub(hub, projects.Single(p => string.Equals(p.Key, "DM", StringComparison.Ordinal)), projects.Single(p => string.Equals(p.Key, "WK", StringComparison.Ordinal)), "", true);
    }

    private static NodeRef R(string node)
    {
        var colon = node.IndexOf(':', StringComparison.Ordinal);
        return new NodeRef(node[..colon], node[(colon + 1)..]);
    }

    public Task NodesAsync(long org, params string[] nodes)
    {
        return NodesAsync(org, [.. nodes.Select(n => (n, R(n).Key))]);
    }

    public Task NodesAsync(long org, params (string Node, string Label)[] nodes)
    {
        return Graph.UpsertNodesAsync(org, [.. nodes.Select(n => new NodeDraft(R(n.Node), n.Label))],
            ChangeContext.Owner, Ct);
    }

    /// <summary>Missing ends are created in <paramref name="org" />.</summary>
    public Task EdgesAsync(long org, params (string From, string Kind, string To)[] edges)
    {
        return Graph.ReplaceEdgesAsync(org, "parser:seed", $"C:/seed{Suffix}/{++_slot}.md",
            [.. edges.Select(e => new EdgeDraft(R(e.From), e.Kind, R(e.To)))],
            ChangeContext.Owner, Ct);
    }

    /// <summary>Replaces the slot's edges; none removes them all.</summary>
    public Task SlotAsync(long org, string slot, params (string From, string Kind, string To)[] edges)
    {
        return Graph.ReplaceEdgesAsync(org, "parser:seed", $"C:/seed{Suffix}/{slot}.md",
            [.. edges.Select(e => new EdgeDraft(R(e.From), e.Kind, R(e.To)))],
            ChangeContext.Owner, Ct);
    }

    /// <summary>Returns the instant of the writes so far and moves the hub's clock a minute on.</summary>
    public DateTimeOffset Tick()
    {
        var at = Hub.Time.GetUtcNow();
        Hub.Time.Advance(TimeSpan.FromMinutes(1));
        return at;
    }

    public async Task<string> FactAsync(long org, long? project, FactType type, string text)
    {
        var fact = await Hub.App.Services.GetRequiredService<IMemoryService>()
            .AddFactAsync(new NewFact(org, project, type, text), ChangeContext.Owner, Ct);
        var node = "fact:" + fact.DisplayId;
        await NodesAsync(org, (node, text));
        return node;
    }

    /// <summary>WK-1 cited by a personal fact of DM (not visible from WK) and by a work fact of WK.</summary>
    public async Task<(string Hidden, string Seen)> CitingWk1Async()
    {
        await NodesAsync(Work, WkTask(1));
        var hidden = await FactAsync(Personal, Cs.Id, FactType.Project, "The hub listens on a pipe.");
        var seen = await FactAsync(Work, Wk.Id, FactType.Project, "The rollout goes region by region.");
        await EdgesAsync(Personal, (hidden, "cites", WkTask(1)), (seen, "cites", WkTask(1)));
        var memory = Hub.App.Services.GetRequiredService<IMemoryService>();
        // the premise: the work project's scope does not see the personal project's fact, the personal scope does
        Assert.Empty(await memory.VisibleFactsAsync([long.Parse(hidden[7..], CultureInfo.InvariantCulture)],
            OrgScope.Project(Wk.Id), Ct));
        Assert.Single(await memory.VisibleFactsAsync([long.Parse(hidden[7..], CultureInfo.InvariantCulture)],
            OrgScope.PersonalOnly, Ct));
        return (hidden, seen);
    }
}
