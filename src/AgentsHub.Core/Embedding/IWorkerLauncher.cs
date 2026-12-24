namespace AgentsHub.Core.Embedding;

/// <summary>Starts the Indexer worker on a pipe name the activator chose. Tests give a fake.</summary>
public interface IWorkerLauncher
{
    /// <summary>Whether a pipe of that name exists now (whoever serves it: the caller checks the server's process at connect).</summary>
    bool PipeExists(string pipeName);

    /// <summary>
    ///     Starts the worker listening on <paramref name="pipeName" />; the returned process is the caller's to stop and
    ///     dispose.
    /// </summary>
    /// <exception cref="AgentsHub.Search.Embeddings.EmbeddingUnavailableException">
    ///     The executable is missing or could not be
    ///     started.
    /// </exception>
    IWorkerProcess Start(string pipeName);
}

/// <summary>A started worker process, held by the activator alone.</summary>
public interface IWorkerProcess : IDisposable
{
    /// <summary>Its process id: the only server the core accepts on its pipe.</summary>
    int Id { get; }

    bool HasExited { get; }

    int? ExitCode { get; }

    /// <summary>The last line the process wrote to its error stream: why it refused to start.</summary>
    string? LastErrorLine { get; }

    /// <summary>Asks it to stop: closes its standard input, which the worker watches. Never throws.</summary>
    void RequestStop();

    /// <summary>Waits for the exit; false when <paramref name="timeout" /> passed first.</summary>
    Task<bool> WaitForExitAsync(TimeSpan timeout);

    /// <summary>Ends it at once, with its children. Never throws.</summary>
    void Kill();
}

/// <summary>
///     One call's hold on a running worker: its pipe, its process id and which start of the worker it is. Dispose it when
///     the call
///     ends; while one is held the worker is not stopped as idle.
/// </summary>
public sealed class WorkerLease : IDisposable
{
    private readonly Action _release;
    private int _released;

    internal WorkerLease(string pipe, int processId, int generation, Action release)
    {
        Pipe = pipe;
        ProcessId = processId;
        Generation = generation;
        _release = release;
    }

    public string Pipe { get; }
    public int ProcessId { get; }

    /// <summary>Counts the worker's starts: a new value is a new process, which must say who it is again.</summary>
    public int Generation { get; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _released, 1) == 0)
            _release();
    }
}