using HotChocolate.Execution;
using HotChocolate.Execution.Configuration;
using HotChocolate.Subscriptions;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     Serialises subscribing: HotChocolate's in-memory topic adds subscribers to a plain list under a read lock
///     (<c>DefaultTopic.TrySubscribe</c>, 16.6.8), so concurrent subscriptions can lose one, which then never delivers.
/// </summary>
public sealed class OneAtATimeReceiver(ITopicEventReceiver inner) : ITopicEventReceiver, IDisposable
{
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>
    ///     Raised once a subscription is in its topic's list: a message sent from then on reaches it (tests deliver on it
    ///     instead of resending on a timer).
    /// </summary>
    internal event Action? Subscribed;

    public void Dispose()
    {
        _one.Dispose();
    }

    public ValueTask<ISourceStream<TMessage>> SubscribeAsync<TMessage>(string topicName,
        CancellationToken cancellationToken = default)
    {
        return SubscribeAsync<TMessage>(topicName, null, null, cancellationToken);
    }

    public async ValueTask<ISourceStream<TMessage>> SubscribeAsync<TMessage>(string topicName, int? bufferCapacity,
        TopicBufferFullMode? bufferFullMode,
        CancellationToken cancellationToken = default)
    {
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var stream = await inner
                .SubscribeAsync<TMessage>(topicName, bufferCapacity, bufferFullMode, cancellationToken)
                .ConfigureAwait(false);
            Subscribed?.Invoke();
            return stream;
        }
        finally
        {
            _one.Release();
        }
    }
}

public static class OneAtATimeReceiverRegistration
{
    /// <summary>
    ///     Puts <see cref="OneAtATimeReceiver" /> over the topic receiver registered so far: call it after the subscriptions'
    ///     provider is added.
    /// </summary>
    /// <exception cref="InvalidOperationException">No topic receiver is registered yet (by a factory).</exception>
    public static IRequestExecutorBuilder AddOneAtATimeReceiver(this IRequestExecutorBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var inner = builder.Services.LastOrDefault(d => d.ServiceType == typeof(ITopicEventReceiver))
                        ?.ImplementationFactory
                    ?? throw new InvalidOperationException(
                        "no topic receiver is registered by a factory: add the subscriptions' provider first");
        builder.Services.Replace(
            ServiceDescriptor.Singleton<ITopicEventReceiver>(sp =>
                new OneAtATimeReceiver((ITopicEventReceiver)inner(sp))));
        return builder;
    }
}