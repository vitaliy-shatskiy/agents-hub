using System.Collections.Concurrent;

namespace AgentsHub.Sessions;

/// <summary>
/// In memory only (no write per tool call): when each session last called the hub, and since when the hub
/// watched without a gap. A session cannot look idle for time the hub was down or the machine asleep.
/// </summary>
public sealed class SessionActivity(TimeProvider time)
{
    /// <summary>
    ///     A longer gap between two Watch calls means the hub was not watching; the job calling it runs hourly.
    /// </summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromHours(2);

    private readonly Lock _gate = new();

    private readonly ConcurrentDictionary<string, DateTimeOffset> _seen = new(StringComparer.Ordinal);
    private DateTimeOffset _since = time.GetUtcNow();
    private DateTimeOffset? _watched;

    public void Touch(string? session)
    {
        if (!string.IsNullOrWhiteSpace(session))
            _seen[session.Trim()] = time.GetUtcNow();
    }

    public DateTimeOffset? LastSeen(string session)
    {
        return _seen.TryGetValue(session, out var at) ? at : null;
    }

    /// <summary>The instant from which this process has watched without a gap longer than MaxGap.</summary>
    public DateTimeOffset Watch()
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            if (_watched is { } last && now - last > MaxGap)
                _since = now;
            _watched = now;
            return _since;
        }
    }
}