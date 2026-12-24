using System.Threading.Channels;
using AgentsHub.Memory.Push;
using AgentsHub.Storage;

namespace AgentsHub.Core;

/// <summary>
///     Records what a session did with the facts it was sent, after the rpc has replied. Notes go into a bounded queue
///     written in order by one loop: a full queue drops the new note, a failed write is logged. A lost usage note costs
///     one ranking count; a lost push record lets the session see the facts twice. Queued notes are dropped at hub stop.
/// </summary>
public sealed partial class FactUsageRecorder(IFactPush push, ILogger<FactUsageRecorder> log) : BackgroundService
{
    public const int Capacity = 256;

    private readonly Channel<Entry> _notes = Channel.CreateBounded<Entry>(new BoundedChannelOptions(Capacity)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropWrite
    });

    private long _pending;

    /// <summary>Queues the note and returns at once; false when the queue is full.</summary>
    public bool Note(string session, long factId, ChangeContext context)
    {
        if (Queue(new Entry(session, factId, 0, context)))
            return true;
        LogDropped(log, factId);
        return false;
    }

    /// <summary>
    ///     Queues the record of a push the session's hook printed (<see cref="IFactPush.Delivered" /> said it is held) and
    ///     returns
    ///     at once; false when the queue is full, and the caller then records it itself.
    /// </summary>
    public bool Delivered(string session, long pushId, ChangeContext context)
    {
        return Queue(new Entry(session, 0, pushId, context));
    }

    private bool Queue(Entry entry)
    {
        Interlocked.Increment(ref _pending);
        if (_notes.Writer.TryWrite(entry))
            return true;
        Interlocked.Decrement(ref _pending);
        return false;
    }

    /// <summary>
    ///     Completes when every note queued so far has been written or has failed (a test waits on it; the hub never
    ///     does).
    /// </summary>
    public async Task WhenIdleAsync(CancellationToken ct)
    {
        while (Interlocked.Read(ref _pending) > 0)
            await Task.Delay(5, ct).ConfigureAwait(false);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var note in _notes.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            try
            {
                if (note.PushId != 0)
                    await push.RecordAsync(note.Session, note.PushId, note.Context, stoppingToken)
                        .ConfigureAwait(false);
                else
                    await push.UsedAsync(note.Session, [note.FactId], note.Context, stoppingToken)
                        .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // a failed note must never stop the hub (a background service's exception stops the host)
                if (note.PushId != 0)
                    LogPushFailed(log, note.Session, ex);
                else
                    LogFailed(log, note.FactId, ex);
            }
            finally
            {
                Interlocked.Decrement(ref _pending);
            }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "the usage of fact {FactId} was not recorded")]
    static partial void LogFailed(ILogger log, long factId, Exception ex);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "the usage of fact {FactId} was not recorded: the queue is full")]
    static partial void LogDropped(ILogger log, long factId);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "a push printed in session {Session} was not recorded: its facts may be pushed again")]
    static partial void LogPushFailed(ILogger log, string session, Exception ex);

    /// <param name="FactId">The fact the session named; 0 in the note of a delivered push.</param>
    /// <param name="PushId">The push a hook printed; 0 in a usage note.</param>
    private readonly record struct Entry(string Session, long FactId, long PushId, ChangeContext Context);
}