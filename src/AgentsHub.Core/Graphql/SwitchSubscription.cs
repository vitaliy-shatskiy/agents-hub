using System.Runtime.CompilerServices;
using AgentsHub.Site;
using HotChocolate;
using HotChocolate.Subscriptions;
using HotChocolate.Types;
using HotChocolate.Types.Relay;
using Microsoft.AspNetCore.Identity;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     A switch's progress (D146): the current step of a running switch, then each step, then <c>done</c> or the error,
///     and the stream completes. It ends with its sign-in (<see cref="StreamSession" />).
/// </summary>
[ExtendObjectType(OperationTypeNames.Subscription)]
public sealed class SwitchSubscription
{
    public async IAsyncEnumerable<SwitchStep> SubscribeToDirectorySwitchAsync([ID("MemoryDirectory")] string id,
        [Service] ITopicEventReceiver receiver,
        [Service] SwitchProgress progress, [Service] IHttpContextAccessor http,
        [Service] SignInManager<SiteUser> signIn, [Service] SiteSessions sessions,
        [Service] TimeProvider time, [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(receiver);
        ArgumentNullException.ThrowIfNull(progress);
        using var session = await StreamSession.OpenAsync(http, signIn, sessions, time, ct).ConfigureAwait(false);
        // the topic first, then the current step: a step published in between comes through the topic, and is not sent twice
        var live = await session.SubscribeAsync<SwitchStep>(receiver, SwitchProgress.Topic(id), ct)
            .ConfigureAwait(false);
        await using (live.ConfigureAwait(false))
        {
            var last = 0;
            if (progress.Current(id) is { } current)
            {
                yield return current;
                last = current.Step;
                if (current.Done || current.Error is not null)
                    yield break;
            }

            var events = live.ReadEventsAsync().WithCancellation(session.Token).ConfigureAwait(false)
                .GetAsyncEnumerator();
            try
            {
                while (await StreamSession.NextAsync(events, ct).ConfigureAwait(false) is (true, { } step))
                {
                    if (!step.Done && step.Error is null && step.Step <= last)
                        continue;
                    yield return step;
                    last = step.Step;
                    if (step.Done || step.Error is not null)
                        yield break;
                }

                throw StreamSession.Ended();
            }
            finally
            {
                await events.DisposeAsync();
            }
        }
    }

    /// <summary>A step of the directory's switch.</summary>
    [Subscribe(With = nameof(SubscribeToDirectorySwitchAsync))]
    public SwitchStep DirectorySwitch([ID("MemoryDirectory")] string id, [EventMessage] SwitchStep step)
    {
        _ = id;
        return step;
    }
}