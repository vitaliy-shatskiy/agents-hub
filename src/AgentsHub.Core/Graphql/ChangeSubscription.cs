using System.Runtime.CompilerServices;
using AgentsHub.Site;
using AgentsHub.Storage;
using HotChocolate;
using HotChocolate.Subscriptions;
using HotChocolate.Types;
using Microsoft.AspNetCore.Identity;

namespace AgentsHub.Core.Graphql;

/// <summary>The subscription root: <c>changes(afterSeq)</c> (D105).</summary>
[GraphQLName("Subscription")]
public sealed class ChangeSubscription
{
    /// <summary>The topic <see cref="ChangeFeed" /> publishes each committed transaction's last Seq to.</summary>
    public const string Topic = "changes";

    /// <summary>
    ///     Changes sent at most from the log before the live ones; past it one <c>truncated</c> event and the client
    ///     refetches.
    /// </summary>
    public const int Cap = 200;

    /// <summary>The error a stream ends with when its sign-in ended; the site confirms over HTTP and shows "Signed out" on a 401 (D121).</summary>
    public const string SessionEndedCode = StreamSession.EndedCode;

    /// <summary>
    ///     Every change after <paramref name="afterSeq" /> in Seq order, then the live ones, never one twice: the topic is
    ///     subscribed before the log is read. The stream ends with its sign-in (<see cref="SessionEndedCode" />).
    /// </summary>
    public async IAsyncEnumerable<ChangeEvent> SubscribeToChangesAsync(long afterSeq,
        [Service] ITopicEventReceiver receiver, [Service] HubReader db,
        [Service] IHttpContextAccessor http, [Service] SignInManager<SiteUser> signIn, [Service] SiteSessions sessions,
        [Service] TimeProvider time,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(receiver);
        using var session = await StreamSession.OpenAsync(http, signIn, sessions, time, ct).ConfigureAwait(false);
        var live = await session.SubscribeAsync<long>(receiver, Topic, ct).ConfigureAwait(false);
        await using (live.ConfigureAwait(false))
        {
            var last = afterSeq;
            var events = live.ReadEventsAsync().WithCancellation(session.Token).ConfigureAwait(false)
                .GetAsyncEnumerator();
            try
            {
                var backlog = await ReadAsync(db, last, session.Token, ct).ConfigureAwait(false);
                while (backlog is { } batch)
                {
                    last = batch.Last;
                    foreach (var change in batch.Changes)
                        yield return change;
                    backlog = null;
                    while (backlog is null)
                    {
                        if (await StreamSession.NextAsync(events, ct).ConfigureAwait(false) is not (true, var seq))
                            throw StreamSession.Ended();
                        if (seq > last)
                            backlog = await ReadAsync(db, last, session.Token, ct).ConfigureAwait(false) ??
                                      throw StreamSession.Ended();
                    }
                }

                throw StreamSession.Ended();
            }
            finally
            {
                await events.DisposeAsync();
            }
        }
    }

    /// <summary>A change after the Seq the client last saw.</summary>
    [Subscribe(With = nameof(SubscribeToChangesAsync))]
    public ChangeEvent Changes(long afterSeq, [EventMessage] ChangeEvent change)
    {
        return change;
    }

    /// <summary>
    ///     The changes after <paramref name="after" /> (at most <see cref="Cap" />, then a <c>truncated</c> event) and the Seq
    ///     to go on
    ///     from: the last one sent, or after a truncation the newest one now.
    /// </summary>
    private static async Task<(IReadOnlyList<ChangeEvent> Changes, long Last)?> ReadAsync(HubReader db, long after,
        CancellationToken session, CancellationToken ct)
    {
        try
        {
            return await ReadAsync(db, after, session).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static Task<(IReadOnlyList<ChangeEvent> Changes, long Last)> ReadAsync(HubReader db, long after,
        CancellationToken ct)
    {
        return db.ReadAsync<(IReadOnlyList<ChangeEvent>, long)>(async (connection, c) =>
        {
            var rows = await ChangeLogReader.SinceAsync(connection, null, after, Cap + 1, c).ConfigureAwait(false);
            if (rows.Count == 0)
                return ([], after);
            List<ChangeEvent> changes =
            [
                .. rows.Take(Cap).Select(r =>
                    new ChangeEvent(r.Seq, r.Entity, r.EntityId, r.Op, r.At, r.Agent, r.Session, false))
            ];
            if (rows.Count <= Cap)
                return (changes, rows[^1].Seq);
            changes.Add(new ChangeEvent(changes[^1].Seq, null, null, null, null, null, null, true));
            return (changes, await ChangeLogReader.NewestSeqAsync(connection, c).ConfigureAwait(false));
        }, ct);
    }
}
