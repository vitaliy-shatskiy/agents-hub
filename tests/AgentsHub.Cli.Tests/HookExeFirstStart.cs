namespace AgentsHub.Cli.Tests;

public sealed class HookExeFirstStart : IAsyncLifetime
{
    public async ValueTask InitializeAsync()
    {
        if (File.Exists(HookExeProcess.Exe))
            await HookExeProcess.WarmUpAsync();
    }

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }
}
