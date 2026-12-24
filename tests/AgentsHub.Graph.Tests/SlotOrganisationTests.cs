using AgentsHub.Graph.Domain;
using AgentsHub.Graph.Persistence;
using AgentsHub.Ubt.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AgentsHub.Graph.Tests;

/// <summary>The organisation a parser slot was written for (<c>SlotOrgId</c>) and the moves it makes readable.</summary>
public sealed class SlotOrganisationTests
{
    private const string Origin = "parser:attr-test";
    private const string Slot = "git:C:/home/kettle";
    private const string Previous = "20261010092428_NodeAttrsAndEdgeLines";

    private static readonly NodeRef Spout = new(NodeKinds.File, "C:/home/kettle/Spout.cs");
    private static readonly NodeRef Lid = new(NodeKinds.File, "C:/home/kettle/Lid.cs");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task WriteAsync(GraphTestHost h, long org, string origin = Origin)
    {
        return h.Graph.ReplaceEdgesAsync(org, origin, Slot, [new EdgeDraft(Spout, EdgeKinds.Cites, Lid)], null,
            [new NodeAttrDraft(Spout, """{ "a": 1 }""", null)], ChangeContext.Hub, Ct);
    }

    private static async Task<(long Spout, long Lid)> OrgsAsync(GraphTestHost h)
    {
        return ((await h.Graph.NodeAsync(Spout, Ct))!.OrgId, (await h.Graph.NodeAsync(Lid, Ct))!.OrgId);
    }

    /// <summary>Both columns nullable and the model has nothing pending.</summary>
    [Fact]
    public async Task Migration_SlotOrganisations_AppliedByTheHubMigration()
    {
        await using var db = await TempHubDb.CreateMigratedAsync([
            HubContextSpec.For<UbtDbContext>(o => new UbtDbContext(o), true),
            HubContextSpec.For<GraphDbContext>(o => new GraphDbContext(o), true)
        ], null, new DerivedSpec(FtsSchema.EnsureAsync, FtsSchema.MissingAsync));

        var (pending, applied) = await db.Reader.ReadAsync<GraphDbContext, (bool, List<string>)>(async (g, c) =>
            (g.Database.HasPendingModelChanges(), [.. await g.Database.GetAppliedMigrationsAsync(c)]), Ct);

        Assert.False(pending);
        Assert.Contains(applied, m => m.EndsWith("_SlotOrganisations", StringComparison.Ordinal));
        Assert.Equal(2, await db.ScalarAsync(
            "SELECT count(*) FROM pragma_table_info('graph_Edge') WHERE name = 'SlotOrgId' AND \"notnull\" = 0")
            + await db.ScalarAsync(
                "SELECT count(*) FROM pragma_table_info('graph_NodeAttr') WHERE name = 'SlotOrgId' AND \"notnull\" = 0"));
    }

    /// <summary>A store at the migration before: its rows keep every value and get no slot organisation.</summary>
    [Fact]
    public async Task Migration_SlotOrganisations_KeepsTheRowsBefore()
    {
        var file = Path.Combine(Path.GetTempPath(), "aghub-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        try
        {
            var options = new DbContextOptionsBuilder<GraphDbContext>().UseSqlite($"Data Source={file};Pooling=False")
                .Options;
            await using var db = new GraphDbContext(options);
            var migrator = AccessorExtensions.GetService<IMigrator>(db);
            await migrator.MigrateAsync(Previous, Ct);
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO graph_Edge (OrgId, FromId, ToId, Kind, Origin, SourcePath, Confidence, IsRemoved, Revision)
                VALUES (7, 1, 2, 'cites', 'parser:attr-test', 'git:C:/home/kettle', 1, 0, 3);
                INSERT INTO graph_NodeAttr (OrgId, NodeId, Origin, SourcePath, Json, IsRemoved, Revision)
                VALUES (7, 1, 'parser:attr-test', 'git:C:/home/kettle', '{{"a":1}}', 0, 4);
                """, Ct);

            await migrator.MigrateAsync(null, Ct);

            var edge = await db.Edges.AsNoTracking().SingleAsync(Ct);
            var attr = await db.NodeAttrs.AsNoTracking().SingleAsync(Ct);
            Assert.Equal((7L, 1L, 2L, "git:C:/home/kettle", 3L, (long?)null),
                (edge.OrgId, edge.FromId, edge.ToId, edge.SourcePath, edge.Revision, edge.SlotOrgId));
            Assert.Equal((7L, """{"a":1}""", 4L, (long?)null),
                (attr.OrgId, attr.Json, attr.Revision, attr.SlotOrgId));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(file);
        }
    }

    /// <summary>A slot moved from work back to personal takes its nodes back: the rows say which organisation they were written for.</summary>
    [Fact]
    public async Task Move_WorkBackToPersonal_TheSlotsNodesComeBack()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await WriteAsync(h, h.Personal);
        await WriteAsync(h, h.Work);
        Assert.Equal((h.Work, h.Work), await OrgsAsync(h));

        await WriteAsync(h, h.Personal);

        Assert.Equal((h.Personal, h.Personal), await OrgsAsync(h));
        Assert.Equal(h.Personal, await h.Db.ScalarAsync("SELECT OrgId FROM graph_Edge WHERE IsRemoved = 0"));
    }

    /// <summary>A personal slot naming a work node it did not bring there is no move back.</summary>
    [Fact]
    public async Task Move_PersonalSlotNamingAWorkNode_NodeStaysWork()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Work, [new NodeDraft(Lid, "Lid.cs")], ChangeContext.Owner, Ct);
        await WriteAsync(h, h.Personal);

        await WriteAsync(h, h.Personal);

        Assert.Equal((h.Personal, h.Work), await OrgsAsync(h));
    }

    /// <summary>The label and flag a work writer gave a node never go to personal with the slot.</summary>
    [Fact]
    public async Task Move_WorkNamedNodeToPersonal_LosesTheWorkLabelAndFlag()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await h.Graph.UpsertNodesAsync(h.Work, [new NodeDraft(Lid, "ACME client billing secret", true)],
            ChangeContext.Owner, Ct);
        await WriteAsync(h, h.Work);

        await WriteAsync(h, h.Personal);

        var lid = (await h.Graph.NodeAsync(Lid, Ct))!;
        Assert.Equal((h.Personal, Lid.Key, false), (lid.OrgId, lid.Label, lid.IsUnresolved));
    }

    /// <summary>Two slots naming the same nodes: moving back to personal brings the nodes back.</summary>
    [Fact]
    public async Task Move_TwoSlotsOfOneRepositoryBackToPersonal_NodesComeBack()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await WriteAsync(h, h.Personal, "parser:a");
        await WriteAsync(h, h.Personal, "parser:b");
        await WriteAsync(h, h.Work, "parser:a");
        await WriteAsync(h, h.Work, "parser:b");
        var there = await OrgsAsync(h);

        await WriteAsync(h, h.Personal, "parser:a");
        await WriteAsync(h, h.Personal, "parser:b");
        await WriteAsync(h, h.Personal, "parser:a");

        Assert.Equal(((h.Work, h.Work), (h.Personal, h.Personal)), (there, await OrgsAsync(h)));
    }

    /// <summary>Rows without a slot organisation move by their own, and the moving write records it.</summary>
    [Fact]
    public async Task Move_RowsWrittenBeforeTheColumn_MoveAndGetTheirSlotOrganisation()
    {
        await using var h = await GraphTestHost.CreateAsync();
        await WriteAsync(h, h.Personal);
        h.Db.Sql("UPDATE graph_Edge SET SlotOrgId = NULL; UPDATE graph_NodeAttr SET SlotOrgId = NULL");

        await WriteAsync(h, h.Work);

        Assert.Equal((h.Work, h.Work), await OrgsAsync(h));
        Assert.Equal(2 * h.Work,
            await h.Db.ScalarAsync("SELECT (SELECT SlotOrgId FROM graph_Edge WHERE IsRemoved = 0)"
                                   + " + (SELECT SlotOrgId FROM graph_NodeAttr WHERE IsRemoved = 0)"));
        await WriteAsync(h, h.Personal);
        Assert.Equal((h.Personal, h.Personal), await OrgsAsync(h));
    }
}
