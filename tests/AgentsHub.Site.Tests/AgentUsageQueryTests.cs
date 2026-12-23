using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using AgentsHub.Core;
using HotChocolate;
using Path = System.IO.Path;

namespace AgentsHub.Site.Tests;

/// <summary>
///     The agent usage snapshot through the hub's schema: its states, and the refresh that runs a fake exporter (a
///     node script
///     written here, never the real one) or starts a fake export task (a test seam; the real start only on a task that
///     does not exist).
/// </summary>
public sealed partial class AgentUsageQueryTests(AgentUsageSchemaFixture schema)
    : IClassFixture<AgentUsageSchemaFixture>, IDisposable
{
    private const string Read = """
                                { agentUsage(from: "2026-10-12T00:00:00Z", to: "2026-10-13T00:00:00Z") {
                                    state generated ageSeconds error runs { ts class model status } quotas { pool } credits { account } down { class } sources { name ok } } }
                                """;

    private const string Refresh = "mutation { refreshAgentUsage { error usage { state generated runs { ts } } } }";
    private static readonly DateTimeOffset Now = new(2026, 10, 12, 12, 0, 0, TimeSpan.Zero);

    private readonly string _tmp = Directory
        .CreateDirectory(Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"))).FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Snapshot => Path.Combine(_tmp, "agent-usage.json");

    public void Dispose()
    {
        Directory.Delete(_tmp, true);
    }

    // the site shows the Agents page only on a hub with a snapshot configured, written yet or not
    [Fact]
    public async Task AgentUsageEnabled_FollowsTheConfiguredSnapshot()
    {
        const string Enabled = "{ agentUsageEnabled }";
        var time = new FakeTimeProvider(Now);

        var off = await RunAsync(Executor(new AgentUsageOptions(null, "unused.js"), time), Enabled);
        var on = await RunAsync(Executor(Options("unused.js"), time), Enabled);

        Assert.False(off.GetProperty("agentUsageEnabled").GetBoolean());
        Assert.True(on.GetProperty("agentUsageEnabled").GetBoolean());
    }

    // catches: a missing or broken snapshot answered as a GraphQL error (the page's error state) instead of a state with empty lists; a run
    // outside [from, to) returned; a snapshot older than an hour not marked stale
    [Fact]
    public async Task Missing_or_bad_snapshot_is_a_state()
    {
        var time = new FakeTimeProvider(Now);
        var executor = Executor(Options("unused.js"), time);

        var missing = (await RunAsync(executor, Read)).GetProperty("agentUsage");
        Assert.Equal("MISSING", missing.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, missing.GetProperty("ageSeconds").ValueKind);
        Assert.Equal(0, missing.GetProperty("runs").GetArrayLength());

        await File.WriteAllTextAsync(Snapshot, "{ \"generated\": ", Ct);
        var unparseable = (await RunAsync(executor, Read)).GetProperty("agentUsage");
        Assert.Equal("UNREADABLE", unparseable.GetProperty("state").GetString());
        Assert.False(string.IsNullOrEmpty(unparseable.GetProperty("error").GetString()));
        Assert.Equal(0, unparseable.GetProperty("runs").GetArrayLength());

        // parses, but a run without its model: not the snapshot's shape
        await File.WriteAllTextAsync(Snapshot,
            """{ "generated": "2026-10-12T11:50:00Z", "runs": [{ "ts": "2026-10-12T10:00:00Z", "class": "claude" }] }""",
            Ct);
        Assert.Equal("UNREADABLE",
            (await RunAsync(executor, Read)).GetProperty("agentUsage").GetProperty("state").GetString());

        await File.WriteAllTextAsync(Snapshot, SnapshotJson("2026-10-12T11:50:00Z"), Ct);
        var ok = (await RunAsync(executor, Read)).GetProperty("agentUsage");
        Assert.Equal("OK", ok.GetProperty("state").GetString());
        Assert.Equal(600, ok.GetProperty("ageSeconds").GetInt64());
        Assert.Equal(JsonValueKind.Null, ok.GetProperty("error").ValueKind);
        // the run of the day before and the one at the period's end are left out
        var runs = ok.GetProperty("runs");
        Assert.Equal(["sonnet"], runs.EnumerateArray().Select(r => r.GetProperty("model").GetString()), StringComparer.Ordinal);
        Assert.Equal("credit-a", ok.GetProperty("credits")[0].GetProperty("account").GetString());
        Assert.Equal("openrouter", ok.GetProperty("quotas")[0].GetProperty("pool").GetString());
        Assert.Equal("local", ok.GetProperty("down")[0].GetProperty("class").GetString());
        Assert.False(ok.GetProperty("sources")[1].GetProperty("ok").GetBoolean());

        time.Advance(TimeSpan.FromMinutes(51));
        var stale = (await RunAsync(executor, Read)).GetProperty("agentUsage");
        Assert.Equal("STALE", stale.GetProperty("state").GetString());
        Assert.Equal(3660, stale.GetProperty("ageSeconds").GetInt64());
        Assert.Equal(1, stale.GetProperty("runs").GetArrayLength());
    }

    // catches: the exporter's own shape - a run with "model": null (a subagent that never resolved one) or "seconds": null (no
    // wall time) - read as an unreadable snapshot, which empties the whole page; an unreadable snapshot's error that only repeats the
    // title instead of saying where the shape broke
    [Fact]
    public async Task Run_without_model_or_seconds_is_read()
    {
        var executor = Executor(Options("unused.js"), new FakeTimeProvider(Now));
        await File.WriteAllTextAsync(Snapshot, """
                                               { "generated": "2026-10-12T11:50:00Z", "runs": [
                                                 { "ts": null, "class": "claude", "model": "sonnet", "status": "ok", "costUsd": 0, "costEstimated": true, "seconds": 1 },
                                                 { "ts": "2026-10-12T09:00:00Z", "class": "claude", "model": null, "effort": null, "status": "no_answer", "costUsd": 0, "costEstimated": true,
                                                   "tokens": { "in": 0, "out": 0, "cacheRead": 0, "cacheWrite": 0 }, "seconds": null, "project": "p" },
                                                 { "ts": "2026-10-12T10:00:00Z", "class": "claude", "model": "opus", "effort": "high", "status": "ok", "costUsd": 0.5, "costEstimated": true,
                                                   "seconds": null } ] }
                                               """, Ct);
        var usage = (await RunAsync(executor,
                Read.Replace("ts class model status", "ts class model status seconds", StringComparison.Ordinal)))
            .GetProperty("agentUsage");
        Assert.Equal("OK", usage.GetProperty("state").GetString());
        var runs = usage.GetProperty("runs");
        // a run without a time (the exporter writes "ts": null when its row had none) is read, in every period, after the timed ones
        Assert.Equal(3, runs.GetArrayLength());
        Assert.Equal(JsonValueKind.Null, runs[2].GetProperty("ts").ValueKind);
        Assert.Equal("sonnet", runs[2].GetProperty("model").GetString());
        Assert.Equal(JsonValueKind.Null, runs[0].GetProperty("model").ValueKind);
        Assert.Equal(JsonValueKind.Null, runs[0].GetProperty("seconds").ValueKind);
        Assert.Equal("opus", runs[1].GetProperty("model").GetString());

        // a field the hub needs still breaks it; the error says where by line and byte, never with the JSON path, which echoes the file's keys
        await File.WriteAllTextAsync(Snapshot,
            """{ "generated": "2026-10-12T11:50:00Z", "runs": [{ "ts": "2026-10-12T10:00:00Z", "class": "claude", "model": "opus", "status": null, "costUsd": 0, "costEstimated": true, "seconds": 1 }] }""",
            Ct);
        var broken = (await RunAsync(executor, Read)).GetProperty("agentUsage");
        Assert.Equal("UNREADABLE", broken.GetProperty("state").GetString());
        Assert.Matches(@"^the JSON breaks or does not fit the snapshot's shape at line 1, byte \d+$",
            broken.GetProperty("error").GetString());
        Assert.DoesNotContain(_tmp, broken.GetProperty("error").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    // catches: a second exporter started by a refresh while one runs; an exporter past the cap left running (its child too) or its
    // overrun answered as a written snapshot
    [Fact]
    public async Task Concurrent_refresh_runs_once()
    {
        var starts = Path.Combine(_tmp, "starts.txt");
        var release = Path.Combine(_tmp, "release");
        var waits = Script("waits.js", $$"""
                                         const fs = require('fs');
                                         fs.appendFileSync({{Js(starts)}}, 'start\n');
                                         const until = Date.now() + 20000;
                                         (function wait() {
                                           if (fs.existsSync({{Js(release)}})) {
                                             fs.writeFileSync({{Js(Snapshot + ".tmp")}}, JSON.stringify({ generated: new Date().toISOString(), runs: [] }));
                                             fs.renameSync({{Js(Snapshot + ".tmp")}}, {{Js(Snapshot)}});
                                             return;
                                           }
                                           if (Date.now() > until) { process.exitCode = 3; return; }
                                           setTimeout(wait, 20);
                                         })();
                                         """);
        var executor = Executor(Options(waits), TimeProvider.System);

        var first = RunAsync(executor, Refresh);
        var second = RunAsync(executor, Refresh);
        await Poll.UntilAsync(() => File.Exists(starts), "the exporter's start line", TestTimeouts.Hang, Ct);
        // the second request joined the run in flight before the release: one that started its own exporter never joins
        await Poll.UntilAsync(() => executor.Exporter.Joined == 1, "the second refresh to join the running exporter",
            TestTimeouts.Hang, Ct);
        await File.WriteAllTextAsync(release, "", Ct);
        var answers = await Task.WhenAll(first, second);
        Assert.Single(await File.ReadAllLinesAsync(starts, Ct));
        foreach (var answer in answers)
        {
            var refresh = answer.GetProperty("refreshAgentUsage");
            Assert.Equal(JsonValueKind.Null, refresh.GetProperty("error").ValueKind);
            Assert.Equal("OK", refresh.GetProperty("usage").GetProperty("state").GetString());
        }

        Assert.Equal(
            answers[0].GetProperty("refreshAgentUsage").GetProperty("usage").GetProperty("generated").GetString(),
            answers[1].GetProperty("refreshAgentUsage").GetProperty("usage").GetProperty("generated").GetString());

        // past the cap: the exporter and its child are killed, the snapshot is the one before
        var pids = Path.Combine(_tmp, "pids.txt");
        var hangs = Script("hangs.js", $$"""
                                         const fs = require('fs');
                                         const child = require('child_process').spawn(process.execPath, ['-e', 'setInterval(() => {}, 1000)'], { stdio: 'ignore' });
                                         // written whole under another name, then renamed: the test polls the file, and on Windows
                                         // a read while node still held it open failed the run (sharing violation, gate 18.11.2026)
                                         fs.writeFileSync({{Js(pids)}} + '.tmp', process.pid + ' ' + child.pid);
                                         fs.renameSync({{Js(pids)}} + '.tmp', {{Js(pids)}});
                                         setTimeout(() => fs.writeFileSync({{Js(Snapshot)}}, '{}'), 30000);
                                         """);
        var before = await File.ReadAllBytesAsync(Snapshot, Ct);
        // the cap runs on a fake clock: once node wrote its pids and the cap's timer exists, moving the clock past the cap
        // is the overrun, however slow node was to start
        var time = new CountingClock(Now);
        var capped = Executor(Options(hangs) with { Cap = TimeSpan.FromSeconds(1) }, time);
        var request = RunAsync(capped, Refresh);
        await Poll.UntilAsync(
            () => time.Armed >= 1 && File.Exists(pids) && ReadShared(pids).Contains(' ', StringComparison.Ordinal),
            "the hanging exporter's pids and the cap's timer", TestTimeouts.Hang, Ct);
        time.Advance(TimeSpan.FromSeconds(1));
        var overrun = (await request).GetProperty("refreshAgentUsage");
        Assert.Equal("the exporter ran longer than 1 s and was stopped; the snapshot is the previous one",
            overrun.GetProperty("error").GetString());
        Assert.Equal(
            answers[0].GetProperty("refreshAgentUsage").GetProperty("usage").GetProperty("generated").GetString(),
            overrun.GetProperty("usage").GetProperty("generated").GetString());
        Assert.Equal(before, await File.ReadAllBytesAsync(Snapshot, Ct));
        foreach (var pid in (await File.ReadAllTextAsync(pids, Ct)).Split(' ').Select(int.Parse))
            await Poll.UntilAsync(() => Exited(pid), $"the killed exporter tree's process {pid} to exit",
                TestTimeouts.Hang, Ct);
    }

    // catches: an exporter that wrote no snapshot (exit 2) answered as a refresh that worked, or its error without the exit code and the
    // last stderr line; exit 1 (written, a source failed) answered as an error
    [Fact]
    public async Task Exporter_failure_is_the_refresh_error()
    {
        var failed = Script("fails.js", """
                                        process.stderr.write('reading sources\ncannot write the snapshot: EACCES\n');
                                        process.exitCode = 2;
                                        """);
        var executor = Executor(Options(failed), TimeProvider.System);
        var refresh = (await RunAsync(executor, Refresh)).GetProperty("refreshAgentUsage");
        Assert.Equal("the exporter exited 2: cannot write the snapshot: EACCES",
            refresh.GetProperty("error").GetString());
        Assert.Equal("MISSING", refresh.GetProperty("usage").GetProperty("state").GetString());

        var sourceFailed = Script("source-failed.js", $$"""
                                                        require('fs').writeFileSync({{Js(Snapshot)}}, JSON.stringify({ generated: new Date().toISOString(), sources: [{ name: 'ledger', ok: false, rows: 0, error: 'ENOENT' }] }));
                                                        process.exitCode = 1;
                                                        """);
        var written =
            (await RunAsync(Executor(Options(sourceFailed), TimeProvider.System), Refresh)).GetProperty(
                "refreshAgentUsage");
        Assert.Equal(JsonValueKind.Null, written.GetProperty("error").ValueKind);
        Assert.Equal("OK", written.GetProperty("usage").GetProperty("state").GetString());
        var generated = written.GetProperty("usage").GetProperty("generated").GetString();

        // exit 1 with the snapshot unchanged: node's own crash, not a written snapshot - the error has the first stderr line, the usage is
        // the previous snapshot
        var wroteNothing = Script("wrote-nothing.js", """
                                                      process.stderr.write('first line\nlast line\n');
                                                      process.exitCode = 1;
                                                      """);
        var unchanged =
            (await RunAsync(Executor(Options(wroteNothing), TimeProvider.System), Refresh)).GetProperty(
                "refreshAgentUsage");
        Assert.Equal("the exporter exited 1 but wrote no snapshot: first line",
            unchanged.GetProperty("error").GetString());
        Assert.Equal(generated, unchanged.GetProperty("usage").GetProperty("generated").GetString());

        var crashes = Script("crashes.js", "require('./not-a-module');");
        var crashed =
            (await RunAsync(Executor(Options(crashes), TimeProvider.System), Refresh)).GetProperty("refreshAgentUsage");
        Assert.StartsWith("the exporter exited 1 but wrote no snapshot: ", crashed.GetProperty("error").GetString(),
            StringComparison.Ordinal);
        Assert.Equal(generated, crashed.GetProperty("usage").GetProperty("generated").GetString());
    }

    // catches: a null in a list answered as an exception or a GraphQL error; a snapshot generated in the future read as ok forever; an
    // oversized file parsed; a path in the error sent to the browser
    [Fact]
    public async Task Null_entry_future_or_oversized_snapshot()
    {
        var time = new FakeTimeProvider(Now);
        var executor = Executor(Options("unused.js"), time);

        await File.WriteAllTextAsync(Snapshot, """{ "generated": "2026-10-12T11:50:00Z", "runs": [null] }""", Ct);
        var nullRun = (await RunAsync(executor, Read)).GetProperty("agentUsage");
        Assert.Equal("UNREADABLE", nullRun.GetProperty("state").GetString());
        Assert.Equal("a list in the snapshot holds a null", nullRun.GetProperty("error").GetString());
        Assert.Equal(0, nullRun.GetProperty("runs").GetArrayLength());

        await File.WriteAllTextAsync(Snapshot,
            """{ "generated": "2026-10-12T11:50:00Z", "sources": [null], "quotas": [], "credits": [], "down": [] }""",
            Ct);
        Assert.Equal("UNREADABLE",
            (await RunAsync(executor, Read)).GetProperty("agentUsage").GetProperty("state").GetString());

        await File.WriteAllTextAsync(Snapshot, "{ \"generated\": ", Ct);
        var unparseable = (await RunAsync(executor, Read)).GetProperty("agentUsage");
        Assert.Equal("the JSON breaks or does not fit the snapshot's shape at line 1, byte 15",
            unparseable.GetProperty("error").GetString());

        // within 5 minutes ahead: clock skew, ok; further: stale, its age 0. The two snapshots have one length, and two writes inside one
        // file-system timestamp tick keep one modified time: each gets its own, as an export minutes apart would, or the second read is the
        // first one's kept parse
        await File.WriteAllTextAsync(Snapshot, SnapshotJson("2026-10-12T12:04:00Z"), Ct);
        File.SetLastWriteTimeUtc(Snapshot, Now.UtcDateTime.AddMinutes(-2));
        var skewed = (await RunAsync(executor, Read)).GetProperty("agentUsage");
        Assert.Equal("OK", skewed.GetProperty("state").GetString());
        Assert.Equal(0, skewed.GetProperty("ageSeconds").GetInt64());
        await File.WriteAllTextAsync(Snapshot, SnapshotJson("2026-10-12T12:06:00Z"), Ct);
        File.SetLastWriteTimeUtc(Snapshot, Now.UtcDateTime.AddMinutes(-1));
        var ahead = (await RunAsync(executor, Read)).GetProperty("agentUsage");
        Assert.Equal("STALE", ahead.GetProperty("state").GetString());
        Assert.Equal(0, ahead.GetProperty("ageSeconds").GetInt64());
        Assert.Equal(1, ahead.GetProperty("runs").GetArrayLength());

        // over 50 MB: never read (a read would be a parse error, not this message)
        var file = new FileStream(Snapshot, FileMode.Create);
        await using (file.ConfigureAwait(false))
        {
            file.SetLength(AgentUsageExporter.MaxSnapshotBytes + 1);
        }

        var large = (await RunAsync(executor, Read)).GetProperty("agentUsage");
        Assert.Equal("UNREADABLE", large.GetProperty("state").GetString());
        Assert.Equal("the snapshot is larger than 50 MB and was not read", large.GetProperty("error").GetString());
    }

    // catches: the kept parse answered for a file the exporter replaced with one of the same length (only its modified time differs)
    [Fact]
    public async Task Changed_snapshot_is_read_again()
    {
        var time = new FakeTimeProvider(Now);
        var executor = Executor(Options("unused.js"), time);
        await File.WriteAllTextAsync(Snapshot, SnapshotJson("2026-10-12T11:50:00Z"), Ct);
        File.SetLastWriteTimeUtc(Snapshot, Now.UtcDateTime.AddMinutes(-10));
        Assert.Equal(600,
            (await RunAsync(executor, Read)).GetProperty("agentUsage").GetProperty("ageSeconds").GetInt64());

        // the exporter's atomic write: a temp file renamed over the snapshot
        var next = Snapshot + ".tmp";
        await File.WriteAllTextAsync(next, SnapshotJson("2026-10-12T11:55:00Z"), Ct);
        File.SetLastWriteTimeUtc(next, Now.UtcDateTime.AddMinutes(-5));
        File.Move(next, Snapshot, true);
        Assert.Equal(300,
            (await RunAsync(executor, Read)).GetProperty("agentUsage").GetProperty("ageSeconds").GetInt64());
    }

    // catches: a refresh with AgentUsage:Task (the installed service) that runs node as the hub's account, starts the task again for a
    // concurrent press, or answers before the task wrote its snapshot; without AgentUsage:Task, a refresh that starts a task instead of node
    [Fact]
    public async Task Export_task_refresh_waits_for_its_snapshot()
    {
        var ran = Path.Combine(_tmp, "node-ran");
        var node = Script("node.js", $"require('fs').writeFileSync({Js(ran)}, '');");
        var starts = new List<string>();
        var release = new TaskCompletionSource();
        var time = new CountingClock(Now);

        Task<string?> StartAsync(string task, CancellationToken ct)
        {
            lock (starts)
            {
                starts.Add(task);
            }

            // the owner's task writes the snapshot later, atomically, as the exporter does
            _ = Task.Run(async () =>
            {
                // the owner's task outlives the call that started it: its write is not cancelled with the caller
                await release.Task.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
                await File.WriteAllTextAsync(Snapshot + ".tmp",
                    SnapshotJson(time.GetUtcNow().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)), ct);
                File.Move(Snapshot + ".tmp", Snapshot, true);
            }, ct);
            return Task.FromResult<string?>(null);
        }

        var executor = Executor(Options(node) with { ExportTask = "AgentsHubUsageExport" }, time, StartAsync);

        var first = RunAsync(executor, Refresh);
        var second = RunAsync(executor, Refresh);
        await Poll.UntilAsync(() => executor.Exporter.Joined == 1, "the second refresh to join the started task",
            TestTimeouts.Hang, Ct);
        // the run's timers on the fake clock: the cap's, then its first snapshot poll - the run waits there, unmoved, so
        // neither request can have answered before the task wrote
        await Poll.UntilAsync(() => time.Armed >= 2, "the started task's first snapshot poll", TestTimeouts.Hang,
            Ct);
        Assert.False(first.IsCompleted || second.IsCompleted, "a refresh answered before the task wrote the snapshot");
        release.SetResult();
        var both = Task.WhenAll(first, second);
        await DriveAsync(time, both);
        foreach (var answer in await both)
        {
            var refresh = answer.GetProperty("refreshAgentUsage");
            Assert.Equal(JsonValueKind.Null, refresh.GetProperty("error").ValueKind);
            Assert.Equal("OK", refresh.GetProperty("usage").GetProperty("state").GetString());
        }

        Assert.Equal(["AgentsHubUsageExport"], starts);
        Assert.False(File.Exists(ran), "node ran although AgentUsage:Task is set");

        var direct = Script("direct.js", $$"""
                                           require('fs').writeFileSync({{Js(Snapshot)}}, JSON.stringify({ generated: new Date().toISOString(), runs: [] }));
                                           """);
        var byNode =
            (await RunAsync(Executor(Options(direct), TimeProvider.System, StartAsync), Refresh)).GetProperty(
                "refreshAgentUsage");
        Assert.Equal(JsonValueKind.Null, byNode.GetProperty("error").ValueKind);
        Assert.Equal(0, byNode.GetProperty("usage").GetProperty("runs").GetArrayLength());
        Assert.Single(starts);
    }

    // catches: a task Task Scheduler would not start answered as a refresh that worked, or without its answer; a task that wrote nothing
    // waited on past the cap or answered as a written snapshot; the real start (schtasks) reporting a missing task as started
    [Fact]
    public async Task Export_task_failure_is_the_refresh_error()
    {
        await File.WriteAllTextAsync(Snapshot, SnapshotJson("2026-10-12T11:50:00Z"), Ct);
        var before = await File.ReadAllBytesAsync(Snapshot, Ct);
        var options = Options("unused.js") with { ExportTask = "AgentsHubUsageExport" };

        var refused =
            (await RunAsync(
                Executor(options, TimeProvider.System, (_, _) => Task.FromResult<string?>("Access is denied.")),
                Refresh))
            .GetProperty("refreshAgentUsage");
        Assert.Equal("the export task AgentsHubUsageExport could not be started: Access is denied.",
            refused.GetProperty("error").GetString());
        Assert.NotEqual("MISSING", refused.GetProperty("usage").GetProperty("state").GetString(), StringComparer.Ordinal);

        var time = new FakeTimeProvider(Now);
        var silent = (await RefreshOnFakeTimeAsync(Executor(options with { Cap = TimeSpan.FromSeconds(1) }, time,
            (_, _) => Task.FromResult<string?>(null),
            (_, _) => Task.FromResult<string?>(null)), time)).GetProperty("refreshAgentUsage");
        Assert.Equal("the export task did not write a new snapshot within 1 s",
            silent.GetProperty("error").GetString());
        Assert.Equal(before, await File.ReadAllBytesAsync(Snapshot, Ct));

        // schtasks /Run on a task that does not exist: nothing is registered or run, its answer is the error
        var absent = $"AgentsHubTest-{Guid.NewGuid():N}";
        var real = (await RunAsync(Executor(Options("unused.js") with { ExportTask = absent }, TimeProvider.System),
                Refresh))
            .GetProperty("refreshAgentUsage").GetProperty("error").GetString();
        var prefix = $"the export task {absent} could not be started: schtasks exited 1: ";
        Assert.StartsWith(prefix, real, StringComparison.Ordinal);
        Assert.True(real!.Length > prefix.Length, real);
        Assert.Equal(before, await File.ReadAllBytesAsync(Snapshot, Ct));
    }

    // catches: a refresh that timed out on the task without saying why - still running (a refresh right after a run), the owner logged off,
    // its last result -; a query that failed, timed out or answered something else turning into a wrong reason; the real query (schtasks)
    // on a task that does not exist answered as a state
    [Fact]
    public async Task Export_task_timeout_says_what_task_scheduler_says()
    {
        await File.WriteAllTextAsync(Snapshot, SnapshotJson("2026-10-12T11:50:00Z"), Ct);
        var options = Options("unused.js") with { ExportTask = "AgentsHubUsageExport", Cap = TimeSpan.FromSeconds(1) };
        const string Header =
            "\"HostName\",\"TaskName\",\"Next Run Time\",\"Status\",\"Logon Mode\",\"Last Run Time\",\"Last Result\",\"Author\"";
        const string Plain = "the export task did not write a new snapshot within 1 s";
        var asked = new List<string>();

        // the cap and Task Scheduler's answer wait run on a fake clock; only the real schtasks query below runs on the machine's
        async Task<string?> ErrorAsync(Func<string, CancellationToken, Task<string?>>? query, string? task = null)
        {
            var time = task is null ? new FakeTimeProvider(Now) : null;
            var executor = Executor(task is null ? options : options with { ExportTask = task },
                time ?? TimeProvider.System,
                (_, _) => Task.FromResult<string?>(null), query);
            var answer = time is null
                ? await RunAsync(executor, Refresh)
                : await RefreshOnFakeTimeAsync(executor, time);
            return answer.GetProperty("refreshAgentUsage").GetProperty("error").GetString();
        }

        Func<string, CancellationToken, Task<string?>> Answer(string row)
        {
            return (task, _) =>
            {
                asked.Add(task);
                return Task.FromResult<string?>($"\r\n{Header}\r\n{row}\r\n");
            };
        }

        Assert.Equal(
            $"{Plain}; Task Scheduler says: status Running, logon mode Interactive only, last run 2026-10-12 11:59:30, last result 267009 (0x41301: the task is still running - a refresh right after a run waits for it)",
            await ErrorAsync(Answer(
                "\"PC\",\"\\AgentsHubUsageExport\",\"2026-10-12 12:14:30\",\"Running\",\"Interactive only\",\"2026-10-12 11:59:30\",\"267009\",\"owner\"")));
        Assert.Equal(["AgentsHubUsageExport"], asked);
        Assert.Equal(
            $"{Plain}; Task Scheduler says: status Ready, logon mode Interactive only, last run 2026-10-12 11:45:00, last result -2147020576 (0x800710E0: Task Scheduler refused to run it - the task runs only while the owner is logged on)",
            await ErrorAsync(Answer(
                "\"PC\",\"\\AgentsHubUsageExport\",\"N/A\",\"Ready\",\"Interactive only\",\"2026-10-12 11:45:00\",\"-2147020576\",\"owner\"")));
        Assert.Equal(
            $"{Plain}; Task Scheduler says: status Ready, logon mode Interactive only, last run 2026-10-12 11:45:00, last result 1 (0x1)",
            await ErrorAsync(Answer(
                "\"PC\",\"\\AgentsHubUsageExport\",\"N/A\",\"Ready\",\"Interactive only\",\"2026-10-12 11:45:00\",\"1\",\"owner\"")));
        // a quote doubled inside a field, a comma inside one
        Assert.Equal(
            $"{Plain}; Task Scheduler says: status Could not \"start\", logon mode Interactive, Background, last run N/A, last result 267011 (0x41303: the task has not run yet)",
            await ErrorAsync(Answer(
                "\"PC\",\"\\AgentsHubUsageExport\",\"N/A\",\"Could not \"\"start\"\"\",\"Interactive, Background\",\"N/A\",\"267011\",\"owner\"")));

        // no answer, a failure, a timeout, an answer that is not its CSV: the message as it was
        Assert.Equal(Plain, await ErrorAsync((_, _) => Task.FromResult<string?>(null)));
        Assert.Equal(Plain, await ErrorAsync((_, _) => throw new InvalidOperationException("no schtasks")));
        Assert.Equal(Plain, await ErrorAsync(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return "never";
        }));
        Assert.Equal(Plain,
            await ErrorAsync((_, _) =>
                Task.FromResult<string?>("INFO: There are no scheduled tasks presently available.")));
        Assert.Equal(Plain, await ErrorAsync(Answer("\"PC\",\"short row\"")));

        // schtasks /Query on a task that does not exist: it reads only, and its failure keeps the message
        Assert.Equal(Plain, await ErrorAsync(null, $"AgentsHubTest-{Guid.NewGuid():N}"));
    }

    private AgentUsageOptions Options(string exporter)
    {
        return new AgentUsageOptions(Snapshot, Path.Combine(_tmp, exporter));
    }

    private string Script(string name, string text)
    {
        File.WriteAllText(Path.Combine(_tmp, name), text);
        return name;
    }

    /// <summary>A path as a JavaScript string literal.</summary>
    private static string Js(string path)
    {
        return JsonSerializer.Serialize(path);
    }

    /// <summary>The class's one schema with a new exporter.</summary>
    private UsageExecutor Executor(AgentUsageOptions options, TimeProvider time,
        Func<string, CancellationToken, Task<string?>>? startTask = null,
        Func<string, CancellationToken, Task<string?>>? queryTask = null)
    {
        return new UsageExecutor(schema,
            new AgentUsageExporter(options, time, startTask: startTask, queryTask: queryTask));
    }

    /// <summary>The request's data; a GraphQL error fails the test (the page would show its error state).</summary>
    private static async Task<JsonElement> RunAsync(UsageExecutor executor, string query)
    {
        var result = await executor.Schema.ExecuteAsync(executor.Exporter, query, Ct);
        using var json = JsonDocument.Parse(result.ToJson());
        Assert.False(json.RootElement.TryGetProperty("errors", out var errors), errors.ToString());
        return json.RootElement.GetProperty("data").Clone();
    }

    /// <summary>
    ///     A refresh whose waits run on <paramref name="time" />: the clock moves one export-task poll at a time until the
    ///     refresh
    ///     answers. A refresh that never answers fails the test after the hang guard (TestTimeouts.Hang) of wall time.
    /// </summary>
    private static async Task<JsonElement> RefreshOnFakeTimeAsync(UsageExecutor executor, FakeTimeProvider time)
    {
        var request = RunAsync(executor, Refresh);
        await DriveAsync(time, request);
        return await request;
    }

    /// <summary>
    ///     Moves <paramref name="time" /> one export-task poll a step until <paramref name="done" /> completes: the exporter
    ///     signals no poll it took, so a bounded poll, failing after the hang guard (TestTimeouts.Hang) of wall time.
    /// </summary>
    private static Task DriveAsync(FakeTimeProvider time, Task done)
    {
        return Poll.UntilAsync(() =>
        {
            if (done.IsCompleted)
                return true;
            time.Advance(TimeSpan.FromMilliseconds(250));
            return false;
        }, "the refresh to answer under a fake clock moved one export-task poll a step", TestTimeouts.Hang, Ct);
    }

    // node's rename still holds the renamed file with delete access for a moment (and a virus scan may open a new file), so a read
    // with File.ReadAllText's FileShare.Read failed the gate of 19.11.2026 with a sharing violation: share everything instead
    private static string ReadShared(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file);
        return reader.ReadToEnd();
    }

    private static bool Exited(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    /// <summary>
    ///     A snapshot generated at <paramref name="generated" /> with a run the day before, one in the period and one at
    ///     its end.
    /// </summary>
    private static string SnapshotJson(string generated)
    {
        return $$"""
                 {
                   "generated": "{{generated}}",
                   "sources": [{ "name": "subagents", "ok": true, "rows": 3, "skipped": 1 }, { "name": "ledger", "ok": false, "rows": 0, "error": "ENOENT" }],
                   "runs": [
                     { "ts": "2026-10-11T23:59:59Z", "class": "claude", "model": "opus", "effort": "high", "status": "ok", "costUsd": 0.5, "costEstimated": true,
                       "tokens": { "in": 1, "out": 2, "cacheRead": 3, "cacheWrite": 4 }, "seconds": 12.5, "project": "agentshub" },
                     { "ts": "2026-10-12T08:00:00Z", "class": "claude", "model": "sonnet", "effort": null, "status": "failed", "costUsd": 0.25, "costEstimated": true,
                       "tokens": { "in": 10, "out": 20, "cacheRead": 30, "cacheWrite": 40 }, "seconds": 3 },
                     { "ts": "2026-10-13T00:00:00Z", "class": "3p", "model": "qwen", "status": "ok", "costUsd": 0, "costEstimated": false, "seconds": 1 }
                   ],
                   "quotas": [{ "pool": "openrouter", "usedToday": 12, "limitToday": 50, "spent": false }],
                   "credits": [{ "account": "credit-a", "grantUsd": 100, "granted": "2026-09-01T00:00:00Z", "expires": "2026-12-01T00:00:00Z", "spentUsd": 40,
                     "leftUsdEstimate": 60, "paceUsdPerDayNeeded": 1.2 }],
                   "down": [{ "class": "local", "reason": "model not loaded", "lastSeen": "2026-10-12T11:40:00Z" }]
                 }
                 """;
    }

    private sealed record UsageExecutor(AgentUsageSchemaFixture Schema, AgentUsageExporter Exporter);
}