using Microsoft.Data.Sqlite;

namespace AgentsHub.Ubt.Tests;

public class LogVerifierTests
{
    [Fact]
    public async Task Verifier_IsCleanAfterRandomCommands_AndCatchesATamperedRow()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var rnd = new Random(42);
        var applied =
            new int[4];
        for (var i = 0; i < 80; i++)
        {
            var n = rnd.Next(1, 20);
            var kind = rnd.Next(4);
            switch (kind)
            {
                case 0:
                    await h.Ubt.CreateTaskAsync(new NewTask("DM", $"t{i}"), ChangeContext.Owner, ct);
                    applied[0]++;
                    break;
                case 1:
                    await h.TryAsync(async () =>
                    {
                        await h.Ubt.SetStatusAsync(new TaskRef($"DM-{n}"), (ItemStatus)rnd.Next(7), null, null,
                            ChangeContext.Owner, ct);
                        applied[1]++;
                    }); break;
                case 2:
                    await h.TryAsync(async () =>
                    {
                        await h.Ubt.AddLinkAsync(new TaskRef($"DM-{n}"), new TaskRef($"DM-{rnd.Next(1, 20)}"),
                            LinkTypes.Blocks, ChangeContext.Owner, ct);
                        applied[2]++;
                    }); break;
                case 3:
                    await h.TryAsync(async () =>
                    {
                        var t = await h.Ubt.GetTaskAsync(new TaskRef($"DM-{n}"), ct);
                        await h.Ubt.UpdateTaskAsync(new TaskRef($"DM-{n}"), new TaskPatch($"u{i}"), t.Revision,
                            ChangeContext.Owner, ct);
                        applied[3]++;
                    }); break;
            }
        }

        Assert.All(applied, count => Assert.True(count >= 3, $"applied per kind: {string.Join(", ", applied)}"));
        Assert.Empty(await h.VerifyLogAsync());
        await h.ExecAsync("UPDATE ubt_Task SET Title = 'tampered' WHERE Number = 1");
        Assert.Contains(await h.VerifyLogAsync(), l => l.Contains("tampered"));
    }

    [Fact]
    public async Task Verifier_ComparesByColumnValue_DecimalTextAndInstants()
    {
        await using var h = await UbtTestHost.CreateAsync();
        var ct = TestContext.Current.CancellationToken;
        await h.SeedAsync();
        var t = await h.Ubt.CreateTaskAsync(new NewTask("DM", "a"), ChangeContext.Owner, ct);
        t = await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"),
            new TaskPatch(Hours: 2.5m, DueAt: DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_123)),
            t.Revision, ChangeContext.Owner, ct);
        // a whole decimal is TEXT '3.0' in the column and the number 3 in the log
        await h.Ubt.UpdateTaskAsync(new TaskRef("DM-1"), new TaskPatch(Hours: 3m), t.Revision, ChangeContext.Owner, ct);
        Assert.Equal("3.0", await ScalarTextAsync(h, "SELECT Hours FROM ubt_Task WHERE Number = 1"));
        Assert.Empty(await h.VerifyLogAsync());
        await h.ExecAsync("UPDATE ubt_Task SET Hours = '2.75' WHERE Number = 1");
        Assert.Equal(["task #1: hours log=3 row=\"2.75\""], await h.VerifyLogAsync());
    }

    /// <summary>SQLite column names are case insensitive: a column mapped under another case is mapped, so a log row lacking it is a defect, not a newer build's column.</summary>
    [Fact]
    public async Task Verifier_MappedColumnInAnotherCase_IsNotANewerColumn()
    {
        await using var h = await UbtTestHost.CreateAsync();
        await using var c = await ScratchAsync(h, "Title TEXT NOT NULL, Extra TEXT NULL", "Title, Extra", "'a', NULL",
            """{"id":1,"title":"a"}""");

        Assert.Equal(["thing #1: extra not in log, row=null"], await VerifyAsync(c, "Id", "TITLE", "EXTRA"));
        Assert.Empty(await VerifyAsync(c, "id", "title"));
    }

    [Fact]
    public async Task Verifier_QuotedNumericDefault_ComparesByTheColumnsAffinity()
    {
        await using var h = await UbtTestHost.CreateAsync();
        await using var c = await ScratchAsync(h,
            "Title TEXT NOT NULL, Level INTEGER NOT NULL DEFAULT '0', Ratio REAL NOT NULL DEFAULT '1.5', Code TEXT NOT NULL DEFAULT '7'",
            "Title", "'a'", """{"id":1,"title":"a"}""");

        Assert.Empty(await VerifyAsync(c, "Id", "Title"));
        await Exec(c, "UPDATE scratch_Thing SET Level = 1");
        Assert.Equal(["thing #1: level not in log, expected=0 row=1"], await VerifyAsync(c, "Id", "Title"));
    }

    [Fact]
    public async Task Verifier_ExpressionDefault_IsReported()
    {
        await using var h = await UbtTestHost.CreateAsync();
        await using var c = await ScratchAsync(h, "Title TEXT NOT NULL, Stamp INTEGER NOT NULL DEFAULT (1 + 1)",
            "Title", "'a'",
            """{"id":1,"title":"a"}""");

        Assert.Equal(["thing #1: stamp not in log, no plain default, row=2"], await VerifyAsync(c, "Id", "Title"));
    }

    private static async Task<SqliteConnection> ScratchAsync(UbtTestHost h, string columns, string insertColumns,
        string values, string after)
    {
        var c = HubDb.Open(h.Db.Options, false);
        await Exec(c, $"CREATE TABLE scratch_Thing (Id INTEGER PRIMARY KEY, {columns})");
        await Exec(c, $"INSERT INTO scratch_Thing (Id, {insertColumns}) VALUES (1, {values})");
        await Exec(c, $"""
                       INSERT INTO log_Change (At, Entity, EntityId, Op, After, Agent, OrgId, ProjectId)
                       VALUES (1, 'thing', 1, 'create', '{after}', 'owner', 1, 1)
                       """);
        return c;
    }

    private static Task<IReadOnlyList<string>> VerifyAsync(SqliteConnection c, params string[] mapped)
    {
        return LogVerifier.VerifyAsync(c, new Dictionary<string, string> { ["thing"] = "scratch_Thing" },
            new Dictionary<string, IReadOnlySet<string>> { ["scratch_Thing"] = new HashSet<string>(mapped) },
            TestContext.Current.CancellationToken);
    }

    private static async Task Exec(SqliteConnection c, string sql)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<string> ScalarTextAsync(UbtTestHost h, string sql)
    {
        await using var conn = HubDb.Open(h.Db.Options, true);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return (string)(await cmd.ExecuteScalarAsync())!;
    }
}