using System.Globalization;
using Microsoft.Data.Sqlite;

namespace AgentsHub.Ubt.Tests;

public sealed class BackupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        HubDbFiles.DeleteTree(_dir);
    }

    [Fact]
    public async Task Backup_WhileAWriterWrites_IsVerified_Consistent_AndDoesNotBlockTheWriter()
    {
        await using var h = await HostWithDataAsync();
        var ct = TestContext.Current.CancellationToken;
        using var stop = new CancellationTokenSource();
        var written = 0;
        var threeWritten = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                await h.Ubt.CreateTaskAsync(new NewTask("DM", $"w{written}"), ChangeContext.Owner,
                    CancellationToken.None);
                if (Interlocked.Increment(ref written) == 3)
                    threeWritten.TrySetResult();
            }
        }, ct);
        await threeWritten.Task.WaitAsync(TestTimeouts.Hang, ct);
        var before = Volatile.Read(ref written);
        var duringSnapshot = 0;

        var results = new List<BackupResult>();
        for (var i = 0; i < 5; i++)
        {
            h.Db.Time.Advance(TimeSpan.FromMinutes(1));
            results.Add(await HubBackup.CreateAsync(h.Db.Options, _dir, UbtTestHost.LoggedTables(), h.Db.Time, _ =>
            {
                // the backup's read snapshot is still open here: a commit that completes now was not blocked by it
                var at = Volatile.Read(ref written);
                Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref written) >= at + 2, TimeSpan.FromSeconds(30)),
                    "two commits while the backup's snapshot was open, within 30 s");
                duringSnapshot += Volatile.Read(ref written) - at;
            }, ct));
        }

        await stop.CancelAsync();
        await writer;

        Assert.True(duringSnapshot >= 10, $"{duringSnapshot} commits while the snapshots were open");
        Assert.True(Volatile.Read(ref written) > before);
        Assert.All(results, r => Assert.True(r.Verified, string.Join("; ", r.Problems)));
        Assert.All(results, r => Assert.Empty(r.Problems));
        Assert.Equal(5, results.Select(r => r.Path).Distinct(StringComparer.Ordinal).Count());
        Assert.All(results, r => Assert.Matches(@"^hub-\d{8}-\d{6}Z\.db$", Path.GetFileName(r.Path)));
        Assert.All(results, r => Assert.Equal(new FileInfo(r.Path).Length, r.Bytes));
        // one file per copy: no temp file, no -wal or -shm beside it
        Assert.Equal(results.Select(r => r.Path).Order(StringComparer.Ordinal), Directory.GetFiles(_dir).Order(StringComparer.Ordinal));

        foreach (var r in results)
        {
            await using var copy = HubDb.Open(new HubDbOptions { Path = r.Path }, true);
            Assert.Equal("ok", Text(copy, "PRAGMA integrity_check"));
            Assert.Empty(await LogVerifier.VerifyAsync(copy, UbtTestHost.LoggedTables(), ct));
            var tasks = Number(copy, "SELECT count(*) FROM ubt_Task");
            Assert.Equal(tasks, Number(copy, "SELECT count(DISTINCT EntityId) FROM log_Change WHERE Entity = 'task'"));
            Assert.InRange(tasks, 20 + 3, 20 + Volatile.Read(ref written));
        }

        var counts = results.Select(r => CountTasks(r.Path)).ToList();
        Assert.Equal(counts.Order(), counts);
        Assert.True(counts[^1] > counts[0]);
    }

    [Fact]
    public async Task TruncatedCopy_IsNotVerified_RenamedBad_AndNotCountedByRetention()
    {
        await using var h = await HostWithDataAsync();
        var ct = TestContext.Current.CancellationToken;
        for (var i = 0; i < HubBackup.KeepVerified; i++)
            Assert.True((await NextAsync(h, null, ct)).Verified);

        var bad = await NextAsync(h, temp =>
        {
            using var f = new FileStream(temp, FileMode.Open, FileAccess.Write);
            f.SetLength(f.Length / 2);
        }, ct);

        Assert.False(bad.Verified);
        Assert.NotEmpty(bad.Problems);
        Assert.EndsWith(".db.bad", bad.Path);
        Assert.True(File.Exists(bad.Path));
        var copies = HubBackup.List(_dir);
        Assert.Equal(bad.Path, copies[0].Path);
        Assert.False(copies[0].Verified);
        // the bad copy is the newest file and took nobody's place
        Assert.Equal(HubBackup.KeepVerified, copies.Count(c => c.Verified));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public async Task CopyThatLostARow_IsNotVerified_AndNamesTheTable()
    {
        await using var h = await HostWithDataAsync();

        var bad = await NextAsync(h, temp =>
        {
            using var c =
                new SqliteConnection(
                    new SqliteConnectionStringBuilder { DataSource = temp, Pooling = false }.ToString());
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA foreign_keys=OFF; DELETE FROM ubt_Task WHERE Number = 3";
            Assert.Equal(1, cmd.ExecuteNonQuery());
        }, TestContext.Current.CancellationToken);

        Assert.False(bad.Verified);
        Assert.EndsWith(".db.bad", bad.Path);
        Assert.Contains(bad.Problems,
            p => p.StartsWith("ubt_Task: 20 rows in the source, 19 in the copy", StringComparison.Ordinal));
        Assert.Contains(bad.Problems, p => p.StartsWith("log: task #", StringComparison.Ordinal));
        // ids and counts only: no title, description or note text leaves the database
        Assert.DoesNotContain(bad.Problems,
            p => p.Contains("task 3", StringComparison.Ordinal) || p.Contains("note on", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Retention_Keeps14NewestVerified_And3NewestBad()
    {
        await using var h = await HostWithDataAsync();
        var ct = TestContext.Current.CancellationToken;
        var verified = new List<string>();
        var bad = new List<string>();
        for (var i = 0; i < 16; i++)
            verified.Add((await NextAsync(h, null, ct)).Path);
        for (var i = 0; i < 4; i++)
            bad.Add((await NextAsync(h, temp => File.WriteAllBytes(temp, new byte[100]), ct)).Path);

        var copies = HubBackup.List(_dir);

        Assert.Equal(verified.Skip(2).Reverse(), copies.Where(c => c.Verified).Select(c => c.Path), StringComparer.Ordinal);
        Assert.Equal(bad.Skip(1).Reverse(), copies.Where(c => !c.Verified).Select(c => c.Path), StringComparer.Ordinal);
        Assert.Equal(17, Directory.GetFiles(_dir).Length);
        Assert.Equal(copies.Select(c => c.At).OrderDescending(), copies.Select(c => c.At));
    }

    [Fact]
    public async Task List_ReadsTheInstantFromTheName_AndIgnoresOtherFiles()
    {
        Directory.CreateDirectory(_dir);
        foreach (var name in new[]
                 {
                     "hub-20261006-031500Z.db", "hub-20261005-031500Z.db.bad", "hub-20261007-031500Z.db.tmp", "hub.db",
                     "notes.txt"
                 })
            await File.WriteAllBytesAsync(Path.Combine(_dir, name), [], TestContext.Current.CancellationToken);

        var copies = HubBackup.List(_dir);

        Assert.Equal(
            [
                (new DateTimeOffset(2026, 10, 6, 3, 15, 0, TimeSpan.Zero), true),
                (new DateTimeOffset(2026, 10, 5, 3, 15, 0, TimeSpan.Zero), false)
            ],
            copies.Select(c => (c.At, c.Verified)));
        Assert.Empty(HubBackup.List(Path.Combine(_dir, "absent")));
    }

    private Task<BackupResult> NextAsync(UbtTestHost h, Action<string>? afterCopy, CancellationToken ct)
    {
        h.Db.Time.Advance(TimeSpan.FromMinutes(1));
        return HubBackup.CreateAsync(h.Db.Options, _dir, UbtTestHost.LoggedTables(), h.Db.Time, afterCopy, ct);
    }

    private static async Task<UbtTestHost> HostWithDataAsync()
    {
        var h = await UbtTestHost.CreateAsync();
        await h.SeedAsync();
        var ct = CancellationToken.None;
        for (var i = 1; i <= 20; i++)
        {
            await h.Ubt.CreateTaskAsync(new NewTask("DM", $"task {i}"), ChangeContext.Owner, ct);
            if (i % 2 == 0)
                await h.Ubt.AddNoteAsync(new TaskRef($"DM-{i}"), $"note on {i}", ChangeContext.Owner, ct);
            if (i > 1)
                await h.Ubt.AddLinkAsync(new TaskRef($"DM-{i - 1}"), new TaskRef($"DM-{i}"), LinkTypes.Blocks,
                    ChangeContext.Owner, ct);
        }

        return h;
    }

    private static long CountTasks(string path)
    {
        using var copy = HubDb.Open(new HubDbOptions { Path = path }, true);
        return Number(copy, "SELECT count(*) FROM ubt_Task");
    }

    private static long Number(SqliteConnection c, string sql)
    {
        return Convert.ToInt64(Scalar(c, sql), CultureInfo.InvariantCulture);
    }

    private static string Text(SqliteConnection c, string sql)
    {
        return (string)Scalar(c, sql);
    }

    private static object Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar()!;
    }
}