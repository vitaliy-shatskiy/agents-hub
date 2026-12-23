using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Security.Cryptography;
using AgentsHub.Site;

namespace AgentsHub.Core;

/// <summary>
///     Step-up grants (D112, D118, D126): a fresh passkey assertion for one action on one subject in one sign-in session,
///     usable once
///     within <see cref="StepUpGrants.Lifetime" />. The action and subject are bound when the ceremony starts (its
///     challenge), so the
///     completion cannot name others. In memory: a restart drops them.
/// </summary>
public interface IStepUpGrants
{
    /// <summary>Records that the ceremony with <paramref name="challenge" /> was started for this action, subject and session.</summary>
    void Bind(string challenge, string action, string subject, string session);

    /// <summary>
    ///     True once, when <paramref name="challenge" /> was bound to the same action, subject and session within
    ///     <see cref="StepUpGrants.CeremonyLifetime" />; the binding is used up either way.
    /// </summary>
    bool TakeBinding(string challenge, string action, string subject, string session);

    /// <summary>
    ///     A grant for <paramref name="action" /> on <paramref name="subject" /> in <paramref name="session" />, issued
    ///     after a fresh assertion.
    /// </summary>
    string Issue(string action, string subject, string session);

    /// <summary>
    ///     True once, for the same action, subject and session, within <see cref="StepUpGrants.Lifetime" /> of the issue; a
    ///     call naming
    ///     another leaves the grant as it was.
    /// </summary>
    bool Consume(string grantId, string action, string subject, string session);

    /// <summary>True while <see cref="Consume" /> with the same arguments would be: nothing is used up.</summary>
    bool Holds(string grantId, string action, string subject, string session);

    /// <summary>
    ///     Records that the passkey creation ceremony with <paramref name="challenge" /> was started in this session after a
    ///     fresh
    ///     <see cref="StepUpGrants.AddPasskeyAction" /> grant. Kept apart from the step-up bindings: no step-up challenge is
    ///     ever a creation's.
    /// </summary>
    void BindCreation(string challenge, string session);

    /// <summary>
    ///     True once, when <paramref name="challenge" /> was bound by <see cref="BindCreation" /> to this session within
    ///     <see cref="StepUpGrants.CeremonyLifetime" />; the binding is used up either way.
    /// </summary>
    bool TakeCreation(string challenge, string session);

    /// <summary>Drops every grant and binding: a sign-out ends every session (D121).</summary>
    void Clear();
}

public sealed class StepUpGrants(TimeProvider time) : IStepUpGrants
{
    /// <summary>The step-up actions the site asks for; <c>/auth/stepup/*</c> refuses any other.</summary>
    public const string RemovePasskeyAction = "remove-passkey";

    /// <inheritdoc cref="RemovePasskeyAction" />
    public const string AddPasskeyAction = "add-passkey";

    private const string Creation = "passkey-creation";

    /// <summary>Every action <c>/auth/stepup/*</c> accepts: the passkey actions and <see cref="OwnerActions" />.</summary>
    public static readonly FrozenSet<string> Actions =
        FrozenSet.ToFrozenSet([
            RemovePasskeyAction, AddPasskeyAction, OwnerActions.ImportDirectory, OwnerActions.SwitchDirectory,
            OwnerActions.SwitchBackDirectory, OwnerActions.MergeFacts
        ], StringComparer.Ordinal);

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    /// <summary>How long a started ceremony may take: Identity's authenticator timeout (5 minutes by default).</summary>
    public static readonly TimeSpan CeremonyLifetime = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<string, Grant> _bindings = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Grant> _creations = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, Grant> _grants = new(StringComparer.Ordinal);

    public void BindCreation(string challenge, string session)
    {
        Prune(_creations);
        _creations[challenge] = new Grant(Creation, Creation, session, time.GetUtcNow() + CeremonyLifetime);
    }

    public bool TakeCreation(string challenge, string session)
    {
        return _creations.TryRemove(challenge, out var binding) && binding.Matches(Creation, Creation, session) &&
               time.GetUtcNow() <= binding.Expires;
    }

    public void Clear()
    {
        _grants.Clear();
        _bindings.Clear();
        _creations.Clear();
    }

    public void Bind(string challenge, string action, string subject, string session)
    {
        Prune(_bindings);
        _bindings[challenge] = new Grant(action, subject, session, time.GetUtcNow() + CeremonyLifetime);
    }

    public bool TakeBinding(string challenge, string action, string subject, string session)
    {
        return _bindings.TryRemove(challenge, out var binding) && binding.Matches(action, subject, session) &&
               time.GetUtcNow() <= binding.Expires;
    }

    public string Issue(string action, string subject, string session)
    {
        Prune(_grants);
        var key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        _grants[key] = new Grant(action, subject, session, time.GetUtcNow() + Lifetime);
        return key;
    }

    public bool Consume(string grantId, string action, string subject, string session)
    {
        return _grants.TryGetValue(grantId, out var grant)
               && grant.Matches(action, subject, session)
               && _grants.TryRemove(new KeyValuePair<string, Grant>(grantId, grant))
               && time.GetUtcNow() <= grant.Expires;
    }

    public bool Holds(string grantId, string action, string subject, string session)
    {
        return _grants.TryGetValue(grantId, out var grant) && grant.Matches(action, subject, session) &&
               time.GetUtcNow() <= grant.Expires;
    }

    private void Prune(ConcurrentDictionary<string, Grant> entries)
    {
        var now = time.GetUtcNow();
        foreach (var (id, entry) in entries)
            if (entry.Expires < now)
                entries.TryRemove(id, out _);
    }

    private sealed record Grant(string Action, string Subject, string Session, DateTimeOffset Expires)
    {
        public bool Matches(string action, string subject, string session)
        {
            return string.Equals(Action, action, StringComparison.Ordinal) && string.Equals(Subject, subject,
                                                                               StringComparison.Ordinal)
                                                                           && string.Equals(Session, session,
                                                                               StringComparison.Ordinal);
        }
    }
}

/// <summary>
///     The site's sign-in sessions as the hub ends them. Any rotation of the security stamp
///     (<see cref="AgentsHub.Site.ISiteService.StampRotated" />) ends every one (<see cref="EndAll" />). A read-only agent
///     session also ends alone (<see cref="End" />), cutting whatever it holds open (<see cref="Hold" />).
/// </summary>
public sealed class SiteSessions : IDisposable
{
    private readonly ConcurrentDictionary<SessionHold, byte> _held = new();
    private readonly ISiteService _site;
    private readonly TimeProvider _time;
    private CancellationTokenSource _current = new();

    public SiteSessions(TimeProvider time, ISiteService site)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(site);
        _time = time;
        _site = site;
        // the stamp's one writer says when it rotated: no sign-out and no other rotation ends the sessions without this
        site.StampRotated += OnStampRotated;
    }

    /// <summary>Cancelled when the sessions open now end.</summary>
    public CancellationToken Token => Volatile.Read(ref _current).Token;

    public void Dispose()
    {
        _site.StampRotated -= OnStampRotated;
        _current.Dispose();
    }

    /// <summary>
    ///     Ends every session open now - the owner's streams and everything a read-only agent session holds open; later ones
    ///     get
    ///     a new token.
    /// </summary>
    public void EndAll()
    {
        // not disposed: a stream that read its token a moment ago still links to it
        Interlocked.Exchange(ref _current, new CancellationTokenSource()).Cancel();
        foreach (var held in _held.Keys)
            held.Cut();
    }

    /// <summary>
    ///     Registers something the read-only agent session <paramref name="session" /> holds open:
    ///     <paramref name="cut" />
    ///     runs once when that session ends, however it ends (<see cref="End" />, <see cref="EndAll" />, the instant of
    ///     <see cref="SessionHold.EndAt" />). Dispose the registration as the held thing closes.
    /// </summary>
    /// <param name="owner">What holds it (the request): <see cref="End" /> can leave that one out.</param>
    public SessionHold Hold(string session, Action cut, object? owner = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(cut);
        var held = new SessionHold(this, session, cut, owner);
        _held[held] = 0;
        return held;
    }

    /// <summary>
    ///     Ends the read-only agent session <paramref name="session" />: cuts everything registered for it - at its expiry, at
    ///     its
    ///     sign-out - except what <paramref name="except" /> holds (the sign-out's own request, which still has to answer).
    /// </summary>
    public void End(string session, object? except = null)
    {
        foreach (var held in _held.Keys)
            if (string.Equals(held.Session, session, StringComparison.Ordinal) &&
                (except is null || !ReferenceEquals(held.Owner, except)))
                held.Cut();
    }

    internal ITimer Timer(SessionHold held, DateTimeOffset until)
    {
        var now = _time.GetUtcNow();
        return _time.CreateTimer(static state =>
        {
            var hold = (SessionHold)state!;
            hold.Sessions.End(hold.Session);
        }, held, until > now ? until - now : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }

    internal void Release(SessionHold held)
    {
        _held.TryRemove(held, out _);
    }

    private void OnStampRotated(object? sender, EventArgs e)
    {
        EndAll();
    }
}

/// <summary>One thing a read-only agent session holds open, as <see cref="SiteSessions.Hold" /> registered it.</summary>
public sealed class SessionHold : IDisposable
{
    private readonly Action _cut;
    private readonly Lock _gate = new();
    private bool _closed;
    private ITimer? _timer;

    internal SessionHold(SiteSessions sessions, string session, Action cut, object? owner)
    {
        Sessions = sessions;
        Session = session;
        Owner = owner;
        _cut = cut;
    }

    public string Session { get; }

    internal SiteSessions Sessions { get; }

    internal object? Owner { get; }

    public void Dispose()
    {
        lock (_gate)
        {
            _closed = true;
            _timer?.Dispose();
            _timer = null;
        }

        Sessions.Release(this);
    }

    /// <summary>
    ///     The session ends at <paramref name="until" /> on the hub's clock: then <see cref="SiteSessions.End" /> runs for it,
    ///     and
    ///     cuts this and everything else it holds.
    /// </summary>
    public void EndAt(DateTimeOffset until)
    {
        lock (_gate)
        {
            if (!_closed)
                _timer ??= Sessions.Timer(this, until);
        }
    }

    /// <summary>Runs the cut, once, unless the held thing closed first: never after <see cref="Dispose" /> returned.</summary>
    internal void Cut()
    {
        lock (_gate)
        {
            if (_closed)
                return;
            _closed = true;
            _cut();
        }
    }
}