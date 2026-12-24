using System.Security.Cryptography;
using AgentsHub.Core;
using Microsoft.Data.Sqlite;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The <c>preflight</c> verb: this build's migration of a database copy, verified like a backup copy.</summary>
public sealed class PreflightTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));

    public PreflightTests()
    {
        Directory.CreateDirectory(_root);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }

    [Fact]
    public async Task Preflight_VerifiedCopy_ExitsZero()
    {
        await using var hub = await TestHub.WithTasksAsync(3);
        var (exit, err) = await Preflight.RunAsync(["--data", hub.CopyTo(Path.GetTempFileName())], Ct);
        Assert.Equal(0, exit);
        Assert.Empty(err);
    }

    [Fact]
    public async Task Preflight_ChangeLogMismatch_ExitsOneAndNamesTask()
    {
        await using var hub = await TestHub.WithTasksAsync(1);
        hub.Sql(
            "UPDATE ubt_Task SET Title = 'edited behind the log' WHERE Number = 1"); // a raw edit: the replay check must catch it
        var (exit, err) = await Preflight.RunAsync(["--data", hub.CopyTo(Path.GetTempFileName())], Ct);
        Assert.Equal(1, exit);
        Assert.Contains(err, l => l.Contains("task", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Preflight_MissingFile_ExitsTwo()
    {
        var (exit, _) =
            await Preflight.RunAsync(["--data", Path.Combine(Path.GetTempPath(), "nope", "missing.db")], Ct);
        Assert.Equal(2, exit);
    }

    [Fact]
    public async Task Preflight_MigratesTheCopy_ModulesFromEnableOnly()
    {
        await using var hub = await TestHub.WithTasksAsync(2); // a hub without graph or memory: no graph_ or mem_ table
        var enabled = hub.CopyTo(Path.Combine(_root, "enabled.db"));
        var plain = hub.CopyTo(Path.Combine(_root, "plain.db"));
        Assert.DoesNotContain(Tables(enabled), t => t.StartsWith("graph_", StringComparison.Ordinal));

        var (exit, err) = await Preflight.RunAsync(["--data", enabled, "--enable", "Graph,Memory"], Ct);
        Assert.True(exit == 0, string.Join("; ", err));
        Assert.Contains("graph_Node", Tables(enabled));
        Assert.Contains(Tables(enabled), t => t.StartsWith("mem_", StringComparison.Ordinal));

        Assert.Equal(0, (await Preflight.RunAsync(["--data", plain], Ct)).Exit);
        Assert.DoesNotContain(Tables(plain),
            t => t.StartsWith("graph_", StringComparison.Ordinal) || t.StartsWith("mem_", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Preflight_MigrationFails_ExitsOne()
    {
        await using var hub = await TestHub.WithTasksAsync(1);
        var copy = hub.CopyTo(Path.Combine(_root, "conflict.db"));
        Exec(copy, "CREATE TABLE graph_Node (Id INTEGER)"); // the graph module's first migration creates this table
        var (exit, err) = await Preflight.RunAsync(["--data", copy, "--enable", "Graph"], Ct);
        Assert.Equal(1, exit);
        Assert.Contains(err, l => l.StartsWith("preflight: the migration failed", StringComparison.Ordinal));
    }

    // catches a migration that drops a table no log row explains
    [Fact]
    public async Task Preflight_RequiredTableMissing_ExitsOneAndNamesIt()
    {
        await using var hub = await TestHub.WithTasksAsync(1);
        var copy = hub.CopyTo(Path.Combine(_root, "dropped.db"));
        Exec(copy, "DROP TABLE sys_Idempotency"); // a storage table with no logged rows
        var (exit, err) = await Preflight.RunAsync(["--data", copy], Ct);
        Assert.Equal(1, exit);
        Assert.Contains(err, l => l.Contains("sys_Idempotency", StringComparison.Ordinal));
    }

    // the installer matches the stdout line
    [Fact]
    public async Task Main_Preflight_PrintsVerifiedAndReturnsTheExitCode()
    {
        await using var hub = await TestHub.WithTasksAsync(1);
        var copy = hub.CopyTo(Path.Combine(_root, "main.db"));
        var (stdout, stderr) = (Console.Out, Console.Error);
        using var output = new StringWriter();
        using var errors = new StringWriter();
        Console.SetOut(output);
        Console.SetError(errors);
        // a regressed dispatch builds a hub instead: on a temp database and a pipe of its own, never the live default ones
        string[] confined =
        [
            $"--Hub:DataPath={Path.Combine(_root, "regressed", "hub.db")}",
            $"--Hub:PipeName=aghub-preflight-{Guid.NewGuid():N}"
        ];
        int verified, missing;
        try
        {
            verified = await Program.Main(["preflight", "--data", copy, .. confined]);
            missing = await Program.Main(["preflight", "--data", Path.Combine(_root, "missing.db"), .. confined]);
        }
        finally
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
        }

        Assert.Equal(0, verified);
        Assert.Equal(2, missing);
        // other tests running in parallel may write to the console too: lines, not the whole text
        Assert.Contains(Preflight.Verified, output.ToString().Split(Environment.NewLine));
        Assert.Contains(errors.ToString().Split(Environment.NewLine),
            l => l.StartsWith("preflight: no database copy at", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Preflight_LeavesLiveDataDirUntouched()
    {
        var live = Directory.CreateDirectory(Path.Combine(_root, "data")).FullName;
        await using var hub = await TestHub.WithTasksAsync(2, ["--Memory:Enabled=true", "--Graph:Enabled=true"],
            Path.Combine(live, "hub.db"));
        var copy = Path.Combine(_root, "elsewhere", "hub.db");
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        var before = Listing(live);

        var (exit, err) = await Preflight.RunAsync(["--data", hub.CopyTo(copy), "--enable", "Graph,Memory"], Ct);

        Assert.True(exit == 0, string.Join("; ", err));
        Assert.Equal(before, Listing(live));
    }

    /// <summary>The <c>-shm</c> file by name only: the live hub's readers write into it.</summary>
    private static IReadOnlyList<string> Listing(string dir)
    {
        return
        [
            .. Directory.GetFiles(dir).Order(StringComparer.Ordinal).Select(f =>
                f.EndsWith("-shm", StringComparison.Ordinal) ? f : $"{f} {Hash(f)}")
        ];
    }

    private static List<string> Tables(string db)
    {
        using var c = Open(db);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table'";
        using var r = cmd.ExecuteReader();
        var names = new List<string>();
        while (r.Read())
            names.Add(r.GetString(0));
        return names;
    }

    private static void Exec(string db, string sql)
    {
        using var c = Open(db);
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static SqliteConnection Open(string db)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db, Pooling = false }.ToString());
        c.Open();
        return c;
    }

    private static string Hash(string file)
    {
        // the live hub holds the file open for writing
        using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(s));
    }
}
