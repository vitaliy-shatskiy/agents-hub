using AgentsHub.Atlas.Persistence;
using AgentsHub.Graph;
using AgentsHub.Graph.Persistence;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Persistence;

namespace AgentsHub.Atlas.Tests;

public sealed class AtlasTestHost : IAsyncDisposable
{
    private static readonly HubContextSpec
        UbtContext = HubContextSpec.For<UbtDbContext>(o => new UbtDbContext(o), true);

    private static readonly HubContextSpec GraphContext =
        HubContextSpec.For<GraphDbContext>(o => new GraphDbContext(o), true);

    private static readonly HubContextSpec AtlasContext =
        HubContextSpec.For<AtlasDbContext>(o => new AtlasDbContext(o), true);

    private AtlasTestHost(TempHubDb db)
    {
        Db = db;
        Ubt = new UbtService(db.Writer, db.Reader, db.Time);
        Graph = new GraphService(db.Writer, db.Reader, Ubt);
        Generations = new AtlasGenerations(db.Writer, db.Reader, db.Time);
    }

    public TempHubDb Db { get; }
    public IUbtService Ubt { get; private set; }
    public GraphService Graph { get; private set; }
    public AtlasGenerations Generations { get; private set; }

    public long Personal { get; private set; }
    public long Work { get; private set; }

    public ValueTask DisposeAsync()
    {
        return Db.DisposeAsync();
    }

    public async Task RestartAsync()
    {
        await Db.RestartAsync();
        Ubt = new UbtService(Db.Writer, Db.Reader, Db.Time);
        Graph = new GraphService(Db.Writer, Db.Reader, Ubt);
        Generations = new AtlasGenerations(Db.Writer, Db.Reader, Db.Time);
    }

    public static async Task<AtlasTestHost> CreateAsync()
    {
        var host = new AtlasTestHost(await TempHubDb.CreateAsync([UbtContext, GraphContext, AtlasContext], null,
            new DerivedSpec(FtsSchema.EnsureAsync, FtsSchema.MissingAsync)));
        host.Personal = await host.Ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner,
            CancellationToken.None);
        host.Work = await host.Ubt.CreateOrgAsync("Acme", DataClass.Work, ChangeContext.Owner, CancellationToken.None);
        return host;
    }
}

/// <summary>
///     Seeds edges as a parser would write them: nodes written <c>kind:key</c>, labelled with the key's last path segment
///     unless a
///     label is given (<c>kind:key=label</c>), an unresolved node marked with a trailing <c>?</c>.
/// </summary>
public static class Seed
{
    public static NodeDraft Node(string spec)
    {
        var unresolved = spec.EndsWith('?');
        if (unresolved)
            spec = spec[..^1];
        var eq = spec.IndexOf('=', StringComparison.Ordinal);
        var label = eq < 0 ? null : spec[(eq + 1)..];
        var r = Ref(eq < 0 ? spec : spec[..eq]);
        return new NodeDraft(r, label ?? r.Key[(r.Key.LastIndexOf('/') + 1)..], unresolved ? true : null);
    }

    public static NodeRef Ref(string spec)
    {
        var colon = spec.IndexOf(':', StringComparison.Ordinal);
        return new NodeRef(spec[..colon], spec[(colon + 1)..]);
    }

    public static Task EdgesAsync(this AtlasTestHost h, string source, params string[] edges)
    {
        return h.EdgesInAsync(h.Personal, source, edges);
    }

    public static async Task EdgesInAsync(this AtlasTestHost h, long org, string source, params string[] edges)
    {
        var drafts = new List<NodeDraft>();
        var list = new List<EdgeDraft>();
        foreach (var e in edges)
        {
            var parts = e.Split(" -", 2);
            var arrow = parts[1].IndexOf("-> ", StringComparison.Ordinal);
            var (from, to) = (Node(parts[0]), Node(parts[1][(arrow + 3)..]));
            drafts.Add(from);
            drafts.Add(to);
            list.Add(new EdgeDraft(from.Ref, parts[1][..arrow], to.Ref));
        }

        await h.Graph.ReplaceEdgesAsync(org, "parser:seed", source, list, ChangeContext.Hub, CancellationToken.None,
            drafts);
    }
}