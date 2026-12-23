
namespace AgentsHub.EndToEnd.Tests;

/// <summary>Two verified backup copies made once by a <see cref="TestHub" />: one holding tasks, one holding none.</summary>
public sealed class RestoreTestCopies : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "aghub-tests", Guid.NewGuid().ToString("N"));

    public string WithTasks { get; private set; } = "";
    public string NoTasks { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        WithTasks = await CopyAsync("with", 3);
        NoTasks = await CopyAsync("none", 0);
    }

    public ValueTask DisposeAsync()
    {
        TempDirs.DeleteTree(_root);
        return ValueTask.CompletedTask;
    }

    private async Task<string> CopyAsync(string name, int tasks)
    {
        var dir = Path.Combine(_root, name);
        await using var hub = await TestHub.StartAsync(dir);
        await hub.SeedAsync();
        for (var i = 1; i <= tasks; i++)
            await hub.Client.AddAsync(new AddRequest { Envelope = TestHub.Owner, Title = $"restore test task {i}" });
        var reply = await hub.Client.BackupAsync(new BackupRequest { Envelope = TestHub.Owner, RunNow = true });
        Assert.True(reply.LastVerified, string.Join("; ", reply.Problems));
        return reply.LastPath;
    }
}
