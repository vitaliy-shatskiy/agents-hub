using System.Threading.Channels;
using AgentsHub.Core.Graphql;
using AgentsHub.Storage;
using HotChocolate.Subscriptions;

namespace AgentsHub.Core;

/// <summary>
///     The post-commit change feed (D105): every committed Seq goes into an unbounded queue, so the writer never waits,
///     and one loop publishes them in order. A failed publish is logged; a later Seq makes streams re-read the log, so
///     nothing is lost.
/// </summary>
public sealed partial class ChangeFeed : BackgroundService
{
    private readonly ILogger<ChangeFeed> _log;
    private readonly ITopicEventSender _sender;

    private readonly Channel<long> _seqs =
        Channel.CreateUnbounded<long>(new UnboundedChannelOptions { SingleReader = true });

    private readonly HubWriter _writer;

    public ChangeFeed(HubWriter writer, ITopicEventSender sender, ILogger<ChangeFeed> log)
    {
        _writer = writer;
        _sender = sender;
        _log = log;
        writer.Committed += Enqueue;
    }

    private void Enqueue(long seq)
    {
        _seqs.Writer.TryWrite(seq);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var seq in _seqs.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            try
            {
                await _sender.SendAsync(ChangeSubscription.Topic, seq, stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // a failed publish must never stop the hub (a background service's exception stops the host)
                LogPublishFailed(_log, seq, ex);
            }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "the change feed could not publish Seq {Seq}")]
    static partial void LogPublishFailed(ILogger log, long seq, Exception ex);

    public override void Dispose()
    {
        _writer.Committed -= Enqueue;
        _seqs.Writer.TryComplete();
        base.Dispose();
    }
}