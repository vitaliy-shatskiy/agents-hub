using AgentsHub.Storage;

namespace AgentsHub.EndToEnd.Tests;

public sealed class BackupTests : IDisposable
{
    private readonly string _backups;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));

    public BackupTests()
    {
        _backups = Path.Combine(_root, "backup");
        Directory.CreateDirectory(_root);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }

    [Fact]
    public async Task Restore_AHubStartsOnABackupCopy_TasksReadable_SearchAndWritesWork()
    {
        string copy;
        await using (var hub = await TestHub.StartAsync(_backups))
        {
            await hub.SeedAsync();
            for (var i = 1; i <= 5; i++)
                await hub.Client.AddAsync(new AddRequest { Envelope = TestHub.Owner, Title = $"restorable row {i}" },
                    cancellationToken: Ct);
            await hub.Client.NoteAsync(
                new NoteRequest { Envelope = TestHub.Owner, Ref = "DM-2", Text = "kept in the copy" },
                cancellationToken: Ct);
            await hub.Client.LinkAsync(
                new LinkRequest { Envelope = TestHub.Owner, From = "DM-1", To = "DM-2", Type = "blocks" },
                cancellationToken: Ct);
            await hub.Client.SessionStartAsync(
                new SessionStartRequest
                { Envelope = new Envelope { Session = "s1", Agent = "a", Cwd = TestHub.RepoPath } },
                cancellationToken: Ct);

            var reply = await hub.Client.BackupAsync(new BackupRequest { Envelope = TestHub.Owner, RunNow = true },
                cancellationToken: Ct);

            Assert.True(reply.Enabled);
            Assert.True(reply.LastVerified, string.Join("; ", reply.Problems));
            Assert.Empty(reply.Problems);
            Assert.Equal(1, reply.Copies);
            Assert.Equal(_backups, Path.GetDirectoryName(reply.LastPath));
            Assert.Equal(HubBackup.List(_backups)[0].At.ToUnixTimeMilliseconds(), reply.LastAtMs);
            copy = reply.LastPath;
            // written after the copy: must not be in the restored hub
            await hub.Client.AddAsync(new AddRequest { Envelope = TestHub.Owner, Title = "after the copy" },
                cancellationToken: Ct);
        }

        // the restore procedure of docs/operations.md: the copy becomes hub.db with no -wal or -shm beside it
        var restored = Path.Combine(_root, "restored", "hub.db");
        Directory.CreateDirectory(Path.GetDirectoryName(restored)!);
        File.Copy(copy, restored);
        await using var
            again = await TestHub.StartAsync(dataPath: restored); // the start migrates and checks the derived objects

        var list = await again.Client.ListAsync(new ListRequest { Envelope = TestHub.Owner, Limit = 50 },
            cancellationToken: Ct);
        Assert.Equal(
            ["restorable row 1", "restorable row 2", "restorable row 3", "restorable row 4", "restorable row 5"],
            list.Tasks.Select(t => t.Title));
        var show = await again.Client.ShowAsync(new ShowRequest { Envelope = TestHub.Owner, Refs = { "DM-2" } },
            cancellationToken: Ct);
        Assert.Equal(["kept in the copy"], show.Items[0].Notes.Select(n => n.Text));
        Assert.Single(show.Items[0].Links);
        Assert.True(show.Items[0].Task.IsBlocked);
        Assert.Equal(["DM-3"],
            (await again.Client.FindAsync(new FindRequest { Envelope = TestHub.Owner, Query = "restorable 3" },
                cancellationToken: Ct)).Hits.Select(h => h.DisplayId));
        // the restored file takes writes, and numbering continues after the copy's last task
        Assert.Equal("DM-6",
            (await again.Client.AddAsync(
                new AddRequest { Envelope = TestHub.Owner, Title = "written after the restore" },
                cancellationToken: Ct)).Task.DisplayId);
    }

    [Fact]
    public async Task BackupRpc_WithoutRunNow_ReportsTheNewestCopy_AndWritesNothing()
    {
        await using var hub = await TestHub.StartAsync(_backups);

        var none = await hub.Client.BackupAsync(new BackupRequest { Envelope = TestHub.Owner }, cancellationToken: Ct);
        Assert.Equal((true, "", false, 0), (none.Enabled, none.LastPath, none.LastVerified, none.Copies));
        Assert.False(Directory.Exists(_backups) && Directory.GetFiles(_backups).Length > 0);

        await hub.Client.BackupAsync(new BackupRequest { Envelope = TestHub.Owner, RunNow = true },
            cancellationToken: Ct);
        var one = await hub.Client.BackupAsync(new BackupRequest { Envelope = TestHub.Owner }, cancellationToken: Ct);
        Assert.Equal((true, 1), (one.LastVerified, one.Copies));
        Assert.Single(Directory.GetFiles(_backups));
    }

    [Fact]
    public async Task Cli_Backup_ExitCodes_0Verified_1NotVerified_2OffOrDown()
    {
        await using var hub = await TestHub.StartAsync(_backups);
        await hub.SeedAsync();

        var none = await AghubAsync(hub.PipeName, "backup");
        Assert.Equal((1, "backup:\n  last: null\n  at: null\n  verified: false\n  copies: 0\n", ""), none);

        var now = await AghubAsync(hub.PipeName, "backup", "--now");
        var path = Assert.Single(Directory.GetFiles(_backups));
        Assert.Equal(0, now.Exit);
        Assert.Matches(
            @"^backup:\n  last: .*hub-\d{8}-\d{6}Z\.db""?\n  at: ""?\d{4}-\d\d-\d\dT\d\d:\d\dZ""?\n  verified: true\n  copies: 1\n$",
            now.Out);
        Assert.Contains(Path.GetFileName(path), now.Out);

        Assert.Equal((0, now.Out, ""), await AghubAsync(hub.PipeName, "backup"));
        var json = await AghubAsync(hub.PipeName, "backup", "--json");
        Assert.Equal(0, json.Exit);
        Assert.Contains("\"lastVerified\": true", json.Out);

        // a newer copy that failed its verification: the last copy is not a backup
        await File.WriteAllBytesAsync(Path.Combine(_backups, "hub-29990101-000000Z.db.bad"), [],
            TestContext.Current.CancellationToken);
        var bad = await AghubAsync(hub.PipeName, "backup");
        Assert.Equal(1, bad.Exit);
        Assert.Contains("hub-29990101-000000Z.db.bad", bad.Out);
        Assert.Contains("  verified: false\n  copies: 1\n", bad.Out);

        var down = await AghubAsync($"agents-hub-test-{Guid.NewGuid():N}", "backup", "--now");
        Assert.Equal((2, ""), (down.Exit, down.Out));
        Assert.StartsWith("error: hub unavailable", down.Error);
    }

    [Fact]
    public async Task Cli_Backup_Exit2_WhenTheHubHasNoBackupDir()
    {
        await using var hub = await TestHub.StartAsync();

        foreach (var args in new string[][] { ["backup"], ["backup", "--now"] })
        {
            var off = await AghubAsync(hub.PipeName, args);
            Assert.Equal((2, ""), (off.Exit, off.Out));
            Assert.StartsWith("error: backups are off", off.Error);
        }
    }

    private Task<(int Exit, string Out, string Error)> AghubAsync(string pipeName, params string[] args)
    {
        var info = AghubRunner.Info(pipeName, Path.Combine(_root, "local"));
        foreach (var a in args)
            info.ArgumentList.Add(a);
        info.ArgumentList.Add("--cwd");
        info.ArgumentList.Add(TestHub.RepoPath);
        return AghubRunner.RunHereAsync(info);
    }
}
