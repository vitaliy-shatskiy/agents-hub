using AgentsHub.Core.Embedding;
using AgentsHub.Search.Embeddings;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>
///     The worker's host in this process. The server process id is this one's unless <see cref="ReportedId" /> says
///     otherwise.
/// </summary>
public sealed class InProcessLauncher(IEmbeddingModel model, int batchSize = 32, int maxBatchChars = 400_000)
    : IWorkerLauncher, IAsyncDisposable
{
    /// <summary>Replaces the worker's own host.</summary>
    public Func<string, IDisposable>? Host { get; init; }

    public int? ReportedId { get; init; }

    private readonly List<string> _pipes = [];

    public IReadOnlyList<string> Pipes => _pipes;

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }

    public bool PipeExists(string pipeName)
    {
        return WorkerPipes.Exists(pipeName);
    }

    public IWorkerProcess Start(string pipeName)
    {
        _pipes.Add(pipeName);
#pragma warning disable CA2000 // the host belongs to the returned process, which stops it
        var host = Host is { } h ? h(pipeName) : TestWorker.Start(model, batchSize, maxBatchChars, pipeName);
#pragma warning restore CA2000
        return new HostProcess(host, ReportedId ?? Environment.ProcessId);
    }

    private sealed class HostProcess(IDisposable host, int id) : IWorkerProcess
    {
        private int _stopped;
        public int Id => id;
        public bool HasExited => Volatile.Read(ref _stopped) == 1;
        public int? ExitCode => HasExited ? 0 : null;
        public string? LastErrorLine => null;

        public void RequestStop()
        {
            Stop();
        }

        public Task<bool> WaitForExitAsync(TimeSpan timeout)
        {
            return Task.FromResult(HasExited);
        }

        public void Kill()
        {
            Stop();
        }

        public void Dispose()
        {
            Stop();
        }

        private void Stop()
        {
            if (Interlocked.Exchange(ref _stopped, 1) == 0)
                host.Dispose();
        }
    }
}
