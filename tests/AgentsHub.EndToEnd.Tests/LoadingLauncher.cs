using AgentsHub.Core.Embedding;
using AgentsHub.Search.Embeddings;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>The "process" starts at once and opens its pipe only at <see cref="Load" />, never without it.</summary>
public sealed class LoadingLauncher(IEmbeddingModel model) : IWorkerLauncher
{
    private readonly TaskCompletionSource _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<string> _pipes = [];

    public IReadOnlyList<string> Pipes
    {
        get
        {
            lock (_pipes)
            {
                return [.. _pipes];
            }
        }
    }

    public bool PipeExists(string pipeName)
    {
        return WorkerPipes.Exists(pipeName);
    }

    public IWorkerProcess Start(string pipeName)
    {
        lock (_pipes)
        {
            _pipes.Add(pipeName);
        }
#pragma warning disable CA2000 // the host belongs to the returned process, which stops it
        var process = new LoadingProcess();
        process.Loading = LoadAsync(pipeName, process);
        return process;
#pragma warning restore CA2000
    }

    public void Load()
    {
        _loaded.TrySetResult();
    }

    private async Task LoadAsync(string pipe, LoadingProcess process)
    {
        try
        {
            await _loaded.Task.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
        }
        catch (TimeoutException)
        {
            return; // nobody called Load: the host is never opened
        }

        process.Worker = await TestWorker.StartAsync(model, pipe: pipe);
    }

    private sealed class LoadingProcess : IWorkerProcess
    {
        private int _stopped;
        private TestWorker? _worker;

        public Task? Loading { get; set; }

        public TestWorker? Worker
        {
            get => Volatile.Read(ref _worker);
            set => Volatile.Write(ref _worker, value);
        }
        public int Id => Environment.ProcessId;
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
                Worker?.Stop();
        }
    }
}
