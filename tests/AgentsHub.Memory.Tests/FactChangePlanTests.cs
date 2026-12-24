namespace AgentsHub.Memory.Tests;

/// <summary>The capsule's fact-change reads run on every session start inside the hook's budget, so there is no fact table scan per change row.</summary>
public class FactChangePlanTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static readonly string[] FactScans = ["SCAN f", "SCAN s", "SCAN p", "SCAN mem_Fact"];

    [Theory]
    [InlineData(nameof(MemoryService.ChangeSql))]
    [InlineData(nameof(MemoryService.NewestChangeSql))]
    public async Task ChangeReads_NeverScanTheFactTable(string which)
    {
        await using var h = await MemoryTestHost.CreateAsync();
        var sql = which == nameof(MemoryService.ChangeSql) ? MemoryService.ChangeSql : MemoryService.NewestChangeSql;
        await using var conn = HubDb.Open(h.Db.Options, true);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "EXPLAIN QUERY PLAN " + sql;
        foreach (var (name, value) in new (string, object)[]
                 {
                     ("$entity", "fact"), ("$after", 0L), ("$upTo", long.MaxValue), ("$scan", 1000), ("$projectId", 1L),
                     ("$projectOrg", 1L),
                     ("$orgs", "[]"), ("$personal", "[1]"), ("$workProject", 1)
                 })
            cmd.Parameters.AddWithValue(name, value);
        var plan = new List<string>();
        await using (var r = await cmd.ExecuteReaderAsync(None))
        {
            while (await r.ReadAsync(None))
                plan.Add(r.GetString(3));
        }

        Assert.NotEmpty(plan);
        Assert.DoesNotContain(plan,
            line => FactScans.Any(s => line == s || line.StartsWith(s + " ", StringComparison.Ordinal)));
        // newest first straight off an index: the reader stops after a page of changes instead of the scan's every row being built and sorted
        Assert.DoesNotContain(plan, line => line.Contains("TEMP B-TREE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SupersedesIndex_Migrated()
    {
        await using var h = await MemoryTestHost.CreateAsync();
        Assert.Equal(1,
            await h.Db.ScalarAsync(
                "SELECT count(*) FROM sqlite_master WHERE type = 'index' AND name = 'IX_mem_Fact_SupersedesId'"));
    }
}