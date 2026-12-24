using AgentsHub.Memory.Persistence;

namespace AgentsHub.Memory.Tests;

public class FactFtsTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task FactFts_MatchesAfterAddUpdateRetire()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var f = await h.Memory.AddFactAsync(h.Fact("Boiler pressure is checked monthly."), ChangeContext.Owner, None);
        Assert.Single(await h.Memory.SearchFactsAsync("boiler", OrgScope.PersonalOnly, 5, None));

        var next = await h.Memory.UpdateFactAsync(new FactRef(f.Id),
            new FactPatch("Radiator pressure is checked monthly."), f.Revision,
            ChangeContext.Owner, None);
        Assert.Empty(await h.Memory.SearchFactsAsync("boiler", OrgScope.PersonalOnly, 5,
            None));
        Assert.Equal(next.Id,
            Assert.Single(await h.Memory.SearchFactsAsync("radiator", OrgScope.PersonalOnly, 5, None)).Id);

        await h.Memory.UpdateFactAsync(new FactRef(next.Id), new FactPatch(HowToApply: "Read the gauge."),
            next.Revision, ChangeContext.Owner, None);
        Assert.Single(await h.Memory.SearchFactsAsync("gauge", OrgScope.PersonalOnly, 5,
            None));

        var live = Assert.Single(await h.Memory.SearchFactsAsync("gauge", OrgScope.PersonalOnly, 5, None));
        await h.Memory.RetireFactAsync(new FactRef(live.Id), null, ChangeContext.Owner, None);
        Assert.Empty(await h.Memory.SearchFactsAsync("gauge", OrgScope.PersonalOnly, 5, None));
        Assert.Equal(await h.Db.ScalarAsync("SELECT count(*) FROM mem_Fact"),
            await h.Db.ScalarAsync("SELECT count(*) FROM mem_FactFts_docsize"));
    }

    [Fact]
    public async Task MissingFtsTrigger_RecreatedAtStart()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        await h.Memory.AddFactAsync(h.Fact("Before."), ChangeContext.Owner, None);
        await h.ExecAsync("DROP TRIGGER mem_fact_fts_ai");
        await using (var conn = HubDb.Open(h.Db.Options, true))
        {
            Assert.Equal(["mem_fact_fts_ai"], await FactFts.MissingAsync(conn, None));
        }

        await h.ExecAsync(
            "INSERT INTO mem_Fact (OrgId, Type, Text, NormalizedHash, ValidFrom, SourceKind, IsStale, CreatedAt, UpdatedAt, Revision) "
            + "VALUES (1, 'User', 'unindexed walrus', 'h', 0, 'owner', 0, 0, 0, 1)");

        await h.RestartAsync();

        await using (var conn = HubDb.Open(h.Db.Options, true))
        {
            Assert.Empty(await FactFts.MissingAsync(conn, None));
        }

        Assert.Single(await h.Memory.SearchFactsAsync("walrus", OrgScope.PersonalOnly, 5,
            None));
        await h.Memory.AddFactAsync(h.Fact("After the restart."), ChangeContext.Owner, None);
        Assert.Single(await h.Memory.SearchFactsAsync("restart", OrgScope.PersonalOnly, 5, None));
    }

    [Fact]
    public async Task MissingFtsTable_ReportedByTheStartCheck()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        await h.ExecAsync("DROP TABLE mem_FactFts");
        await using var conn = HubDb.Open(h.Db.Options, true);
        Assert.Contains(FactFts.Table, await FactFts.MissingAsync(conn, None));
    }
}