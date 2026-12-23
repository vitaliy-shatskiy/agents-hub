using AgentsHub.Core.Embedding;
using AgentsHub.Search.Embeddings;
using Grpc.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.EndToEnd.Tests;

public sealed partial class WorkerTests
{
    private sealed class ListLog<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Text)> Lines { get; } = [];

        public int Warnings
        {
            get
            {
                lock (Lines)
                {
                    return Lines.Count(l => l.Level == LogLevel.Warning);
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            lock (Lines)
            {
                Lines.Add((logLevel, formatter(state, exception)));
            }
        }
    }

    private sealed class FakeProcess(string pipe) : IWorkerProcess
    {
        public string Pipe => pipe;
        public bool PipeOpen { get; set; }
        public bool StopRequested { get; private set; }
        public bool Killed { get; private set; }
        public bool Disposed { get; private set; }
        public int Id { get; } = Random.Shared.Next(100_000, 200_000);
        public int? ExitCode { get; set; }
        public string? LastErrorLine { get; set; }
        public bool HasExited => ExitCode is not null;

        public void RequestStop()
        {
            StopRequested = true;
            ExitCode = 0;
            PipeOpen = false;
        }

        public Task<bool> WaitForExitAsync(TimeSpan timeout)
        {
            return Task.FromResult(HasExited);
        }

        public void Kill()
        {
            Killed = true;
            ExitCode = -1;
            PipeOpen = false;
        }

        public void Dispose()
        {
            Disposed = true;
        }
    }

    private sealed class FakeLauncher : IWorkerLauncher
    {
        public bool OpensPipe { get; set; } = true;
        public int? ExitsWith { get; set; }
        public string? Error { get; set; }
        public string? CannotStart { get; set; }
        public List<FakeProcess> Started { get; } = [];

        /// <summary>Only a pipe one of its processes opened: the name is the activator's, unique to the start.</summary>
        public bool PipeExists(string pipeName)
        {
            return Started.Any(p => p.PipeOpen && string.Equals(p.Pipe, pipeName, StringComparison.Ordinal));
        }

        public IWorkerProcess Start(string pipeName)
        {
            if (CannotStart is not null)
                throw new EmbeddingUnavailableException(CannotStart);
            var p = new FakeProcess(pipeName)
            { PipeOpen = OpensPipe && ExitsWith is null, ExitCode = ExitsWith, LastErrorLine = Error };
            Started.Add(p);
            return p;
        }
    }

    private sealed class Eco : IEcoSignal
    {
        public bool Paused { get; set; }
    }

    /// <summary>A worker of a build before the protocol version: it answers no version.</summary>
    private sealed class UnversionedEmbedder : Embedder.EmbedderBase
    {
        public int Embeds { get; private set; }

        public override Task<EmbedInfoReply> Info(EmbedInfoRequest request, ServerCallContext context)
        {
            return Task.FromResult(new EmbedInfoReply
            { Model = "fake-model-1", Dimensions = 32, MaxInputTokens = 512 });
        }

        public override Task<EmbedReply> Embed(EmbedRequest request, ServerCallContext context)
        {
            Embeds++;
            return Task.FromResult(new EmbedReply { Model = "fake-model-1" });
        }
    }

    /// <summary>A model whose first call waits for <c>release</c>.</summary>
    private sealed class GatedModel(Task release) : IEmbeddingModel
    {
        private readonly HashModel _inner = new();
        private int _calls;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public EmbeddingModelInfo Info => _inner.Info;

        public async Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, EmbedRole role,
            CancellationToken ct)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                Entered.TrySetResult();
                // the hold ignores the call's token: the test lets the slow batch go
                await release.WaitAsync(TestTimeouts.Hang, CancellationToken.None);
            }

            return await _inner.EmbedAsync(texts, role, ct);
        }
    }

    /// <summary>Runs one action at its Nth reading after <see cref="Arm" />: an interleaving made exact.</summary>
    private sealed class HookedClock(DateTimeOffset start) : FakeTimeProvider(start)
    {
        private int _left;
        private Action? _then;

        public void Arm(int reading, Action then)
        {
            _then = then;
            _left = reading;
        }

        public override DateTimeOffset GetUtcNow()
        {
            var now = base.GetUtcNow();
            if (_left > 0 && --_left == 0)
            {
                var then = _then!;
                _then = null;
                then();
            }

            return now;
        }
    }

    private sealed class RecordingLauncher(IWorkerLauncher inner) : IWorkerLauncher
    {
        public List<int> Pids { get; } = [];

        public bool PipeExists(string pipeName)
        {
            return inner.PipeExists(pipeName);
        }

        public IWorkerProcess Start(string pipeName)
        {
            var process = inner.Start(pipeName);
            lock (Pids)
            {
                Pids.Add(process.Id);
            }

            return process;
        }
    }

    /// <summary>Answers "no pipe" to the first look after each start: a late pipe made certain.</summary>
    private sealed class LatePipeLauncher(IWorkerLauncher inner) : IWorkerLauncher
    {
        private bool _missNext;

        public bool PipeExists(string pipeName)
        {
            if (!_missNext)
                return inner.PipeExists(pipeName);
            _missNext = false;
            return false;
        }

        public IWorkerProcess Start(string pipeName)
        {
            _missNext = true;
            return inner.Start(pipeName);
        }
    }

    private sealed class FakeLifetime : IHostApplicationLifetime, IDisposable
    {
        private readonly CancellationTokenSource _stopping = new();
        public TaskCompletionSource StopRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Dispose()
        {
            _stopping.Dispose();
        }

        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => _stopping.Token;
        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
            StopRequested.TrySetResult();
        }
    }

    private sealed class ScriptedRefresh(params Func<EmbedBatch>[] runs) : IEmbeddingRefresh
    {
        public int Runs { get; private set; }

        public Task<EmbedBatch> RunBatchAsync(int batch, CancellationToken ct)
        {
            var run = Runs++;
            return Task.FromResult(run < runs.Length ? runs[run]() : EmbedBatch.Empty);
        }

        public async Task<int> RunOnceAsync(int batch, CancellationToken ct)
        {
            return (await RunBatchAsync(batch, ct)).Embedded;
        }

        public Task<int> PendingAsync(CancellationToken ct)
        {
            return Task.FromResult(0);
        }
    }
}
