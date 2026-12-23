using System.Runtime.CompilerServices;
using AgentsHub.Site;
using HotChocolate;
using HotChocolate.Execution;
using HotChocolate.Subscriptions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

namespace AgentsHub.Core.Graphql;

/// <summary>
///     The sign-in a subscription stream runs under (D121). No stream opens for a stale security stamp, and
///     <see cref="Token" /> is cancelled when the sign-in ends: sign-out, stamp rotation, ticket expiry or a read-only
///     session's own end. Such a stream ends with <see cref="EndedCode" />, never a bare complete; a cookie slid over HTTP
///     outlives the ticket, so the client confirms over HTTP before showing "Signed out".
/// </summary>
public sealed class StreamSession : IDisposable
{
    /// <summary>The error a stream ends with when its sign-in ended (sign-out, expiry, a stale cookie).</summary>
    public const string EndedCode = "SESSION_ENDED";

    private readonly CancellationTokenSource _expiry;
    private readonly CancellationTokenSource _linked;
    private SessionHold? _held;

    private StreamSession(TimeSpan left, TimeProvider time, CancellationToken transport, CancellationToken ended)
    {
        _expiry = new CancellationTokenSource(left > TimeSpan.Zero ? left : TimeSpan.Zero, time);
        _linked = CancellationTokenSource.CreateLinkedTokenSource(transport, ended, _expiry.Token);
    }

    /// <summary>Cancelled when the sign-in ended, or the transport's own token was.</summary>
    public CancellationToken Token => _linked.Token;

    public void Dispose()
    {
        // the registration first: a cut never runs on a disposed source
        _held?.Dispose();
        _linked.Dispose();
        _expiry.Dispose();
    }

    /// <summary>The sign-in of the request the stream is asked over.</summary>
    /// <param name="ct">The transport's own token.</param>
    /// <exception cref="GraphQLException">No live sign-in stands behind the request (<see cref="EndedCode" />).</exception>
    public static async Task<StreamSession> OpenAsync(IHttpContextAccessor? http, SignInManager<SiteUser> signIn,
        SiteSessions sessions, TimeProvider time,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signIn);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(time);
        // the sessions' token first: a sign-out landing during the checks below cancels this one
        var ended = sessions.Token;
        var context = http?.HttpContext;
        var ticket = context is null ? null : await context.AuthenticateAsync().ConfigureAwait(false);
        if (ticket is not { Succeeded: true, Properties.ExpiresUtc: { } expires }
            || await signIn.ValidateSecurityStampAsync(ticket.Principal).ConfigureAwait(false) is null)
            throw Ended();
        // a read-only agent session ends at its own end, whatever expiry its ticket carries
        var end = ReadOnlySession.Until(ticket.Principal) is { } until && until < expires ? until : expires;
        var stream = new StreamSession(end - time.GetUtcNow(), time, ct, ended);
        if (ReadOnlySession.Is(ticket.Principal) && SiteHosting.Session(ticket.Principal) is { } session)
        {
            // the stream ends with its session by itself, whatever carries it: registered like the request it runs in
            stream._held = sessions.Hold(session, stream._linked.Cancel);
            stream._held.EndAt(end);
        }

        return stream;
    }

    /// <summary>The topic's events for as long as the sign-in lasts.</summary>
    /// <exception cref="GraphQLException">The sign-in ended meanwhile (<see cref="EndedCode" />).</exception>
    public async Task<ISourceStream<T>> SubscribeAsync<T>(ITopicEventReceiver receiver, string topic,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(receiver);
        try
        {
            return await receiver.SubscribeAsync<T>(topic, Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw Ended(); // a sign-out or the expiry since the stamp check: never a bare complete
        }
    }

    /// <summary>
    ///     The next event of a stream read under <see cref="Token" />; none when the sign-in ended (or the topic closed): the
    ///     stream then ends with <see cref="Ended" />. The transport's own cancellation (<paramref name="ct" />) still throws.
    /// </summary>
    public static async Task<(bool More, T? Event)> NextAsync<T>(
        ConfiguredCancelableAsyncEnumerable<T>.Enumerator events, CancellationToken ct)
    {
        try
        {
            return await events.MoveNextAsync() ? (true, events.Current) : (false, default);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (false, default);
        }
    }

    /// <summary>
    ///     What a stream ends with when its sign-in ended: the site confirms over HTTP and shows "Signed out" on a 401
    ///     there.
    /// </summary>
    public static GraphQLException Ended()
    {
        return new GraphQLException(ErrorBuilder.New().SetMessage("the sign-in ended: sign in again").SetCode(EndedCode)
            .Build());
    }
}