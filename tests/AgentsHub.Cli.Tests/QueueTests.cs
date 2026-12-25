using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Cli.Queue;
using Grpc.Core;

namespace AgentsHub.Cli.Tests;

public sealed class QueueTests : IDisposable
{
    /// <summary>A full path: with its <c>..</c> segments a deep checkout passes MAX_PATH and the process does not start.</summary>
    private static readonly string Probe = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..",
        "..", "QueueAppendProbe", "bin",
        Path.GetFileName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)))!,
        "net11.0", "QueueAppendProbe.exe"));

    private readonly string _root = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));

    private string QueueDir => Path.Combine(_root, "queue");

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    // the seam: the file system's append-only handle under writers of other processes; every line waits for the disk
    [Fact]
    [Trait("Category", "Integration")]
    public async Task FourProcesses_AppendAtOnce_EveryLineWholeAndOnce()
    {
        Directory.CreateDirectory(_root);
        var barrier = Path.Combine(_root, "start");
        var probes = Enumerable.Range(1, 4).Select(i => Process.Start(new ProcessStartInfo(Probe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            ArgumentList = { QueueDir, barrier, "2000", i.ToString(CultureInfo.InvariantCulture) }
        })!).ToList();
        try
        {
            await File.WriteAllTextAsync(barrier, "go", TestContext.Current.CancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(4));
            foreach (var p in probes)
            {
                await p.WaitForExitAsync(timeout.Token);
                Assert.True(p.ExitCode == 0, await p.StandardError.ReadToEndAsync(timeout.Token));
            }
        }
        finally
        {
            foreach (var p in probes)
            {
                if (!p.HasExited)
                    p.Kill();
                p.Dispose();
            }
        }

        var lines = Directory.GetFiles(QueueDir, "*.jsonl").SelectMany(File.ReadAllLines).ToList();
        foreach (var line in lines)
            Assert.Equal(JsonValueKind.Object, JsonElement.Parse(line).ValueKind);
        Assert.Equal(8_000, lines.Count);
        Assert.Equal(8_000,
            lines.Select(l => JsonElement.Parse(l).GetProperty("key").GetString()).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task TwoQuickOfflineAdds_GetDistinctPlaceholders()
    {
        var hub = Offline();
        var first = await hub.RunAsync("add", "--title", "a");
        var second = await hub.RunAsync("add", "--title", "b");

        Assert.Equal(0, first.Exit);
        Assert.Equal(0, second.Exit);
        var placeholders = new[] { first.Out, second.Out }.Select(o =>
            Regex.Match(o, @"^queued: (?<placeholder>DM-\?[a-z2-7]{6}) \(hub unavailable\)\n\z", RegexOptions.None, TimeSpan.FromSeconds(5)).Groups["placeholder"].Value).ToList();
        Assert.All(placeholders, p => Assert.NotEqual("", p, StringComparer.Ordinal));
        Assert.NotEqual(placeholders[0], placeholders[1], StringComparer.Ordinal);
        var queued = QueuedLines();
        Assert.Equal(placeholders, queued.Select(l => l.GetProperty("placeholder").GetString()), StringComparer.Ordinal);
    }

    [Fact]
    public async Task OfflineAdd_PlaceholderComesFromTheKeysRandomTail_AndTheLineCarriesTheSentKey()
    {
        var hub = Offline();
        var add = await hub.RunAsync("add", "--title", "a", "--size", "S");

        var sent = hub.One<AddRequest>("Add");
        var line = Assert.Single(QueuedLines());
        Assert.Equal(sent.Envelope.IdempotencyKey, line.GetProperty("key").GetString());
        Assert.Equal("Add", line.GetProperty("rpc").GetString());
        Assert.Equal(FakeHub.Repo, line.GetProperty("envelope").GetProperty("cwd").GetString());
        Assert.Equal("S", line.GetProperty("payload").GetProperty("size").GetString());
        var tail = Guid.Parse(sent.Envelope.IdempotencyKey).ToByteArray(true)[10..];
        Assert.Equal($"DM-?{LocalQueue.Base32(tail)[..6]}", line.GetProperty("placeholder").GetString());
        Assert.Equal($"queued: DM-?{LocalQueue.Base32(tail)[..6]} (hub unavailable)\n", add.Out);
    }

    [Fact]
    public async Task OfflineAdd_UnknownProject_UsesQuestionMarkKey()
    {
        var hub = Offline(false);
        var add = await hub.RunAsync("add", "--title", "a");

        Assert.Equal(0, add.Exit);
        Assert.Matches(@"^queued: \?-\?[a-z2-7]{6} \(hub unavailable\)\n\z", add.Out);
    }

    [Fact]
    public async Task OfflineNote_IsQueuedByRpcName()
    {
        var hub = Offline();
        var note = await hub.RunAsync("note", "DM-?abcdef", "--text", "later");

        Assert.Equal((0, "queued: Note (hub unavailable)\n", ""), note);
        var line = Assert.Single(QueuedLines());
        Assert.Equal("DM-?abcdef", line.GetProperty("payload").GetProperty("ref").GetString());
        Assert.False(line.TryGetProperty("placeholder", out var p) && p.ValueKind != JsonValueKind.Null);
    }

    [Fact]
    public async Task OfflineWrite_OverFourKilobytes_IsRefusedExit2()
    {
        var hub = Offline();
        var note = await hub.RunAsync("note", "DM-1", "--text", new string('x', 4200));

        Assert.Equal((2, "", "error: too large to queue; hub unavailable\n"), note);
        Assert.False(Directory.Exists(QueueDir) && Directory.GetFiles(QueueDir).Length > 0);
    }

    [Fact]
    public async Task OfflineRead_IsNotQueued_Exit2()
    {
        var hub = Offline();
        var ready = await hub.RunAsync("ready");

        Assert.Equal(2, ready.Exit);
        Assert.False(Directory.Exists(QueueDir) && Directory.GetFiles(QueueDir).Length > 0);
    }

    [Fact]
    public void Mentions_SkipsAFileHeldExclusively()
    {
        Directory.CreateDirectory(QueueDir);
        var dateFile = Path.Combine(QueueDir, DateTimeOffset.UtcNow.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".jsonl");
        File.WriteAllText(dateFile, "DM-?abcdef\n");

        using (var stream = new FileStream(dateFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(new LocalQueue(QueueDir).Mentions("DM-?abcdef"));
        }

        Assert.True(new LocalQueue(QueueDir).Mentions("DM-?abcdef"));
    }

    [Fact]
    public async Task SuccessfulCall_WithQueueFiles_AsksTheHubToReplay()
    {
        var hub = Offline();
        await hub.RunAsync("note", "DM-1", "--text", "queued");
        hub.Replies.Remove("Note");
        hub.Calls.Clear();

        var note = await hub.RunAsync("note", "DM-1", "--text", "online");

        Assert.Equal(0, note.Exit);
        Assert.Equal(["Note", "ReplayQueue"], hub.Calls.Select(c => c.Rpc), StringComparer.Ordinal);
    }

    [Fact]
    public async Task ReplayThatSetLinesAside_IsReportedOnStderr_TheVerbStillSucceeds()
    {
        var hub = Offline();
        await hub.RunAsync("note", "DM-1", "--text", "queued");
        hub.Replies["Note"] = _ => new NoteReply { NoteId = 1, DisplayId = "DM-1" };
        hub.Replies["ReplayQueue"] = _ => new ReplayQueueReply { Applied = 1, Rejected = 2, FilesDeleted = 1 };

        var rejected = await hub.RunAsync("note", "DM-1", "--text", "online");
        // the fake hub leaves the queue file where it is, so the next successful call asks for a replay again
        hub.Answer("ReplayQueue", _ => new ReplayQueueReply { Applied = 3, FilesDeleted = 1 });
        var clean = await hub.RunAsync("note", "DM-1", "--text", "online again");

        Assert.Equal((0, "noted: DM-1\n"), (rejected.Exit, rejected.Out));
        Assert.Equal(
            $"warning: 2 queued writes were not applied: the hub set them aside, each with its reason, in {Path.Combine(QueueDir, "*.rejected.jsonl")}\n",
            rejected.Error);
        Assert.Equal((0, "noted: DM-1\n", ""), clean);
    }

    private FakeHub Offline(bool knownProject = true)
    {
        var hub = new FakeHub { Env = { ["AGHUB_QUEUE_DIR"] = QueueDir, ["LOCALAPPDATA"] = _root } };
        foreach (var rpc in new[] { "Add", "Note", "Ready" })
            hub.Replies[rpc] = _ => throw new RpcException(new Status(StatusCode.Unavailable, "no pipe"));
        if (knownProject)
        {
            Directory.CreateDirectory(Path.Combine(_root, "AgentsHub"));
            File.WriteAllText(Path.Combine(_root, "AgentsHub", "projects.json"),
                JsonSerializer.Serialize(new Dictionary<string, string>(StringComparer.Ordinal) { [FakeHub.Repo] = "DM" }));
        }

        return hub;
    }

    private List<JsonElement> QueuedLines()
    {
        return
        [
            .. Directory.GetFiles(QueueDir, "*.jsonl").Order(StringComparer.Ordinal).SelectMany(File.ReadAllLines)
                .Select(l => JsonElement.Parse(l))
        ];
    }
}