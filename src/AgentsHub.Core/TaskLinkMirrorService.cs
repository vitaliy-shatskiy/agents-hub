using System.Threading.Channels;
using AgentsHub.Graph.Indexing;
using AgentsHub.Storage;

namespace AgentsHub.Core;

/// <summary>
///     Keeps the graph's mirror of UBT task links (D153) current: one reconcile at start, then one after a committed
///     <c>link</c> row (debounced 500 ms). Its own write adds no <c>link</c> row, so it never re-triggers itself. A failed
///     reconcile is logged; the next link change or start reconciles everything.
/// </summary>
public sealed partial class TaskLinkMirrorService : BackgroundService
{
    private const string LinkEntity = "link";
    internal static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(500);
    private readonly ILogger<TaskLinkMirrorService> _log;
    private readonly TaskLinkMirror _mirror;
    private readonly HubReader _reader;

    private readonly Channel<long> _seqs =
        Channel.CreateUnbounded<long>(new UnboundedChannelOptions { SingleReader = true });

    private readonly HubWriter _writer;

    private readonly TimeProvider _time;

    public TaskLinkMirrorService(HubWriter writer, HubReader reader, TaskLinkMirror mirror, TimeProvider time,
        ILogger<TaskLinkMirrorService> log)
    {
        ArgumentNullException.ThrowIfNull(writer);
        _writer = writer;
        _reader = reader;
        _mirror = mirror;
        _log = log;
        _time = time;
        writer.Committed += Enqueue;
    }

    /// <summary>Runs on the writer's loop: hands the Seq over and returns.</summary>
    private void Enqueue(long seq)
    {
        _seqs.Writer.TryWrite(seq);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        // the horizon before the start-up run: a link written while it runs is looked at afterwards
        long looked = 0;
        try
        {
            looked = await NewestSeqAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            // from the log's start: the first look then finds any link row
            LogLookFailed(_log, 0, 0, ex);
        }

        await ReconcileAsync(stoppingToken).ConfigureAwait(false);
        while (await _seqs.Reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false))
        {
            await Task.Delay(Debounce, _time, stoppingToken).ConfigureAwait(false);
            var latest = looked;
            while (_seqs.Reader.TryRead(out var seq))
                latest = Math.Max(latest, seq);
            if (latest <= looked)
                continue;
            var after = looked;
            looked = latest;
            try
            {
                if (!await HasLinkRowAsync(after, latest, stoppingToken).ConfigureAwait(false))
                    continue;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // the look failed: reconcile anyway rather than miss a link
                LogLookFailed(_log, after, latest, ex);
            }

            await ReconcileAsync(stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task ReconcileAsync(CancellationToken ct)
    {
        try
        {
            var run = await _mirror.ReconcileAsync(ChangeContext.Hub, ct).ConfigureAwait(false);
            LogReconciled(_log, run.Projects, run.Added, run.Removed, run.CrossOrg, run.SlotsEmptied);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // a failed reconcile must never stop the hub (a background service's exception stops the host)
            LogReconcileFailed(_log, ex);
        }
    }

    private Task<long> NewestSeqAsync(CancellationToken ct)
    {
        return _reader.ReadAsync((c, t) => ChangeLogReader.NewestSeqAsync(c, t), ct);
    }

    private Task<bool> HasLinkRowAsync(long after, long until, CancellationToken ct)
    {
        return _reader.ReadAsync(
            async (c, t) =>
                (await ChangeLogReader.BetweenAsync(c, after, until, [LinkEntity], 1, t).ConfigureAwait(false)).Count >
                0, ct);
    }

    [LoggerMessage(Level = LogLevel.Debug,
        Message =
            "task links mirrored: {Projects} projects, {Added} edges added, {Removed} removed, {CrossOrg} across organisations, {Emptied} slots emptied")]
    static partial void LogReconciled(ILogger log, int projects, int added, int removed, int crossOrg, int emptied);

    [LoggerMessage(Level = LogLevel.Error, Message = "the task-link mirror could not reconcile the graph")]
    static partial void LogReconcileFailed(ILogger log, Exception ex);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "the task-link mirror could not read the change log after Seq {After} to {Until}")]
    static partial void LogLookFailed(ILogger log, long after, long until, Exception ex);

    public override void Dispose()
    {
        _writer.Committed -= Enqueue;
        _seqs.Writer.TryComplete();
        base.Dispose();
    }
}