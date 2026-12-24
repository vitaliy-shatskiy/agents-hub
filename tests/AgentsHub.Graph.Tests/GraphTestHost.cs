using AgentsHub.Graph.Persistence;
using AgentsHub.Ubt;
using AgentsHub.Ubt.Domain;
using AgentsHub.Ubt.Persistence;

namespace AgentsHub.Graph.Tests;

/// <summary>A temp hub with the UBT and Graph contexts; organisations "Personal" and "Acme" (work).</summary>
public sealed class GraphTestHost : IAsyncDisposable
{
    private static readonly HubContextSpec
        UbtContext = HubContextSpec.For<UbtDbContext>(o => new UbtDbContext(o), true);

    private static readonly HubContextSpec GraphContext =
        HubContextSpec.For<GraphDbContext>(o => new GraphDbContext(o), true);

    private GraphTestHost(TempHubDb db)
    {
        Db = db;
        Ubt = new UbtService(db.Writer, db.Reader, db.Time);
        Graph = new GraphService(db.Writer, db.Reader, Ubt);
    }

    public TempHubDb Db { get; }
    public IUbtService Ubt { get; }
    public GraphService Graph { get; }
    public long Personal { get; private set; }
    public long Work { get; private set; }

    public ValueTask DisposeAsync()
    {
        return Db.DisposeAsync();
    }

    public static async Task<GraphTestHost> CreateAsync()
    {
        var host = new GraphTestHost(await TempHubDb.CreateAsync([UbtContext, GraphContext], null,
            new DerivedSpec(FtsSchema.EnsureAsync, FtsSchema.MissingAsync)));
        host.Personal = await host.Ubt.CreateOrgAsync("Personal", DataClass.Personal, ChangeContext.Owner,
            CancellationToken.None);
        host.Work = await host.Ubt.CreateOrgAsync("Acme", DataClass.Work, ChangeContext.Owner, CancellationToken.None);
        return host;
    }
}
