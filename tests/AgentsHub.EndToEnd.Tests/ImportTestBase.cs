namespace AgentsHub.EndToEnd.Tests;

/// <summary><c>aghub import</c> through the built exe over fictional fixtures.</summary>
public abstract class ImportTestBase : IAsyncDisposable
{
    private protected const int SourceRows = 16;

    private protected static readonly string Backlog =
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "backlog-sample.jsonl");

    private protected static readonly string Threads =
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "open-threads-sample.md");

    private readonly string _localAppData =
        Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));

    public ValueTask DisposeAsync()
    {
        if (Directory.Exists(_localAppData))
            Directory.Delete(_localAppData, true);
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    /// <summary>The capsule of a new session; its delivery is not acknowledged.</summary>
    private protected static async Task<string> CapsuleAsync(TestHub hub)
    {
        return (await hub.Client.SessionStartAsync(
            new SessionStartRequest
            {
                Envelope = new Envelope
                { Session = $"capsule-{Guid.NewGuid():N}", Agent = "e2e-agent", Cwd = TestHub.RepoPath }
            },
            cancellationToken: TestContext.Current.CancellationToken)).Text;
    }

    private protected Task<(int Exit, string Out, string Error)> ImportAsync(TestHub hub, params string[] extra)
    {
        return AghubAsync(hub.PipeName,
            ["import", "backlog", "--file", Backlog, "--open-threads", Threads, "--project", "DM", .. extra]);
    }

    private protected Task<(int Exit, string Out, string Error)> VerifyAsync(TestHub hub)
    {
        return AghubAsync(hub.PipeName, "import", "verify", "--file", Backlog, "--open-threads", Threads, "--project",
            "DM");
    }

    private protected static async Task<IReadOnlyList<TaskInfo>> TasksAsync(TestHub hub)
    {
        return
        [
            .. (await hub.Client.ListAsync(new ListRequest { Envelope = TestHub.Owner, ProjectKey = "DM", Limit = 200 },
                cancellationToken: TestContext.Current.CancellationToken)).Tasks
        ];
    }

    private protected Task<(int Exit, string Out, string Error)> AghubAsync(string pipeName, params string[] args)
    {
        var info = AghubRunner.Info(pipeName, _localAppData);
        foreach (var a in args)
            info.ArgumentList.Add(a);
        info.ArgumentList.Add("--cwd");
        info.ArgumentList.Add(TestHub.RepoPath);
        info.Environment["CLAUDE_CODE_SESSION_ID"] = "e2e-session";
        info.Environment["AI_AGENT"] = "e2e-agent";
        return AghubRunner.RunHereAsync(info);
    }
}
