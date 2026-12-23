namespace AgentsHub.Memory.Tests;

public class FactVisiblePlanTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Theory]
    [InlineData(nameof(MemoryService.ChangeSql))]
    [InlineData(nameof(MemoryService.NewestChangeSql))]
    public async Task ChangeReads_NeverScanTheCardPositions(string which)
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
        Assert.DoesNotContain(plan, line => line == "SCAN cf" || line.StartsWith("SCAN cf ", StringComparison.Ordinal));
    }
}