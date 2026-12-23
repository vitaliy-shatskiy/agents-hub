using System.Text.RegularExpressions;
using AgentsHub.Core;
using AgentsHub.Core.Queue;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>A hub core that can be stopped and started again over the same database, pipe and queue directory.</summary>
public sealed partial class CliTestEnv : IAsyncDisposable
{
    private readonly string _dbPath;
    private readonly string _root;
    private WebApplication? _app;

    private CliTestEnv()
    {
        _root = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));
        LocalAppData = Path.Combine(_root, "local");
        QueueDir = Path.Combine(LocalAppData, "AgentsHub", "queue");
        RepoDir = Path.Combine(_root, "repo");
        _dbPath = Path.Combine(_root, "hub.db");
        Directory.CreateDirectory(RepoDir);
    }

    public string LocalAppData { get; }

    public string QueueDir { get; }

    public string RepoDir { get; }

    public string SessionKey { get; } = $"e2e-session-{Guid.NewGuid():N}";

    public QueueReplayer Replayer => (_app ?? throw new InvalidOperationException("the hub is stopped")).Services
        .GetRequiredService<QueueReplayer>();

    public string PipeName { get; } = $"agents-hub-test-{Guid.NewGuid():N}";

    public async ValueTask DisposeAsync()
    {
        await StopHubAsync();
        Directory.Delete(_root, true);
    }

    public static async Task<CliTestEnv> CreateAsync()
    {
        var env = new CliTestEnv();
        await env.StartHubAsync();
        var project = await env.AghubAsync($"project add --key DM --name \"Demo\" --path \"{env.RepoDir}\"");
        Assert.True(project.ExitCode == 0, project.Stderr);
        await env.StartSessionAsync(env.SessionKey);
        return env;
    }

    /// <summary>The start replays the queue before this returns.</summary>
    /// <param name="swap">A swap id: a swap-private start, which serves only its swap pipe and replays nothing.</param>
    public async Task StartHubAsync(string? swap = null)
    {
        _app = Program.Build([
            $"--Hub:PipeName={PipeName}", $"--Hub:DataPath={_dbPath}", $"--Hub:QueueDir={QueueDir}",
            "--Logging:LogLevel:Default=Warning", .. swap is null ? Array.Empty<string>() : [$"--Hub:Swap={swap}"]
        ], LazyGraphql.Apply);
        await _app.StartAsync(TestContext.Current.CancellationToken);
    }

    public async Task StopHubAsync()
    {
        if (_app is null)
            return;
        await _app.StopAsync(TestContext.Current.CancellationToken);
        await _app.DisposeAsync();
        _app = null;
    }

    /// <summary>
    ///     Runs <c>aghub</c> with <paramref name="commandLine" />, the cwd of <see cref="RepoDir" /> and this session;
    ///     <paramref name="offline" />
    ///     points it at a pipe nobody serves, <paramref name="pipe" /> at that pipe.
    /// </summary>
    public async Task<(int ExitCode, string Stdout, string Stderr)> AghubAsync(string commandLine, bool offline = false,
        string? pipe = null)
    {
        var info = AghubRunner.Info(offline ? $"agents-hub-test-{Guid.NewGuid():N}" : pipe ?? PipeName, LocalAppData);
        info.Arguments = $"{commandLine} --cwd \"{RepoDir}\"";
        info.Environment["CLAUDE_CODE_SESSION_ID"] = SessionKey;
        info.Environment["AI_AGENT"] = "e2e-agent";
        return await AghubRunner.RunAsync(info);
    }

    /// <summary>Runs <c>aghub hook</c> the way Claude Code does: event JSON on stdin, no <c>--cwd</c>, no session variable.</summary>
    /// <param name="trace">Sets <c>AGHUB_HOOK_TRACE=1</c>.</param>
    public async Task<(int ExitCode, string Stdout, string Stderr)> HookAsync(string verb, string stdin,
        bool trace = false)
    {
        var info = AghubRunner.Info(PipeName, LocalAppData);
        info.Arguments = $"hook {verb}";
        info.Environment.Remove("CLAUDE_CODE_SESSION_ID");
        if (trace)
            info.Environment["AGHUB_HOOK_TRACE"] = "1";
        else
            info.Environment.Remove("AGHUB_HOOK_TRACE");
        var (exit, stdout, stderr) = await AghubRunner.RunAsync(info, stdin);
        return (exit, stdout, WithoutJournalCap(stderr));
    }

    /// <summary>
    ///     A loaded machine may outlast the 100 ms cap of the run journal; the hook then says so in one stderr line, which is no
    ///     output of the verb (the cap itself: HookRunLogTests, on a fake clock). Any other journal failure stays.
    /// </summary>
    internal static string WithoutJournalCap(string stderr)
    {
        return JournalCap().Replace(stderr, "");
    }

    [GeneratedRegex(@"^aghub hook [a-z -]+: run journal not written: the write outlasted \d+ ms\r?\n", RegexOptions.Multiline, 1000)]
    private static partial Regex JournalCap();

    /// <summary>The <c>SessionStart</c> rpc alone: the capsule is never reported delivered.</summary>
    public Task<CapsuleReply> StartSessionAsync(string sessionKey)
    {
        return CallAsync(c =>
            c.SessionStartAsync(new SessionStartRequest { Envelope = Envelope(sessionKey) }).ResponseAsync);
    }

    public async Task<IReadOnlyList<string>> HeartbeatLinesAsync(string sessionKey)
    {
        return
        [
            .. (await CallAsync(c =>
                c.HeartbeatAsync(new HeartbeatRequest { Envelope = Envelope(sessionKey) }).ResponseAsync)).Lines
        ];
    }

    public async Task<IReadOnlyList<TaskInfo>> ListAsync()
    {
        return
        [
            .. (await CallAsync(c =>
                c.ListAsync(new ListRequest { Envelope = Envelope(), ProjectKey = "DM", Limit = 200 }).ResponseAsync))
            .Tasks
        ];
    }

    public Task<ReplayQueueReply> ReplayAsync()
    {
        return CallAsync(c => c.ReplayQueueAsync(new ReplayQueueRequest { Envelope = Envelope() }).ResponseAsync);
    }

    public IReadOnlyDictionary<string, byte[]> SnapshotQueue()
    {
        return Directory.GetFiles(QueueDir).ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);
    }

    public void RestoreQueue(IReadOnlyDictionary<string, byte[]> snapshot)
    {
        foreach (var (name, bytes) in snapshot)
            File.WriteAllBytes(Path.Combine(QueueDir, name), bytes);
    }

    private Envelope Envelope(string? session = null)
    {
        return new Envelope { Session = session ?? SessionKey, Agent = "e2e-agent", Cwd = RepoDir };
    }

    private async Task<T> CallAsync<T>(Func<Hub.HubClient, Task<T>> call)
    {
        using var channel = TestHub.Channel(PipeName);
        return await call(new Hub.HubClient(channel));
    }
}
