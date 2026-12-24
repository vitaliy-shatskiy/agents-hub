namespace AgentsHub.Storage.Tests;

public class ChangeLogOwnerWritesTests
{
    private const string Site = "site:abc";
    private const long Now = 100_000_000;
    private static readonly string[] Ubt = ["task", "note", "task-label", "link"];

    private static async Task<IReadOnlyList<long>> WritesAsync(
        params (long At, string Entity, string Op, string? Changed, string? Session, string? Agent, long? Write)[] rows)
    {
        await using var db = await TempHubDb.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await using var c = HubDb.Open(db.Options, false);
        foreach (var x in rows)
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = """
                              INSERT INTO log_Change (At, Entity, EntityId, Op, After, Changed, Session, Account, Model, Agent, Tokens, OrgId, ProjectId, WriteId)
                              VALUES ($at, $entity, 1, $op, '{}', $changed, $session, NULL, NULL, $agent, NULL, NULL, NULL, $write)
                              """;
            cmd.Parameters.AddWithValue("$at", x.At);
            cmd.Parameters.AddWithValue("$entity", x.Entity);
            cmd.Parameters.AddWithValue("$op", x.Op);
            cmd.Parameters.AddWithValue("$changed", (object?)x.Changed ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$session", (object?)x.Session ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$agent", (object?)x.Agent ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$write", x.Write is { } w ? w : DBNull.Value);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        return await ChangeLogReader.SiteWritesAsync(c, Ubt, DateTimeOffset.FromUnixTimeMilliseconds(Now - 1000), ct);
    }

    [Fact]
    public async Task SiteWrites_OwnerSiteRowsOfTheEntities_NewestFirst()
    {
        var writes = await WritesAsync(
            (Now, "task", "update", "[]", Site, "owner", 1),
            (Now, "note", "create", null, Site, "owner", 2),
            (Now, "task", "update", "[]", "s1", "a1", 3),
            (Now, "fact", "update", "[]", Site, "owner", 4),
            (Now, "task", "update", "[]", Site, "owner", 5),
            (Now, "fact", "update", "[]", Site, "owner", 5));

        Assert.Equal([2L, 1L], writes);
    }

    [Fact]
    public async Task SiteWrites_CliOwnerSigninNullWriteAndSchema_AreNot()
    {
        var writes = await WritesAsync(
            (Now, "task", "update", "[]", "cli-session", "owner", 1),
            (Now, "task", "update", "[]", "site:signin", "owner", 2),
            (Now, "task", "update", "[]", Site, "owner", null),
            (Now, "task", "schema", "[]", Site, "owner", 4),
            (Now, "task", "update", "[]", null, "owner", 5),
            (Now, "task", "update", "[]", Site, "owner", 6));

        Assert.Equal([6L], writes);
    }

    [Fact]
    public async Task SiteWrites_CreateWithNumberBumpAndNewLabel_IsAStep()
    {
        var writes = await WritesAsync(
            (Now, "project", "update", """[{"f":"nextNumber","old":1}]""", Site, "owner", 1),
            (Now, "task", "create", null, Site, "owner", 1),
            (Now, "label", "create", null, Site, "owner", 1),
            (Now, "task-label", "create", null, Site, "owner", 1));

        Assert.Equal([1L], writes);
    }

    [Fact]
    public async Task SiteWrites_ProjectRowChangingMoreThanTheNumber_IsNot()
    {
        var writes = await WritesAsync(
            (Now, "project", "update", """[{"f":"nextNumber","old":1},{"f":"name","old":"x"}]""", Site, "owner", 1),
            (Now, "task", "create", null, Site, "owner", 1),
            (Now, "project", "update", """[{"f":"nextNumber","old":1}]""", Site, "owner", 2),
            (Now, "label", "create", null, Site, "owner", 3));

        Assert.Empty(writes);
    }

    [Fact]
    public async Task SiteWrites_OlderThanSince_Stops()
    {
        var writes = await WritesAsync(
            (Now - 5000, "task", "update", "[]", Site, "owner", 1),
            (Now, "task", "update", "[]", Site, "owner", 2));

        Assert.Equal([2L], writes);
    }
}