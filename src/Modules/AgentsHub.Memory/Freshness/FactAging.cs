namespace AgentsHub.Memory.Freshness;

/// <summary>When a fact no source marked stale is still shown with <c>check:</c>: past its expiry, or unused for the aging period.</summary>
/// <remarks>Standing facts and facts with a check or citation do not age. Aging never retires, deletes or marks stale.</remarks>
public static class FactAging
{
    public const int DefaultUnusedDays = 45;

    public const int DefaultSpreadDays = 30;

    public const int MaxSpreadDays = 90;

    /// <summary>0 to <paramref name="spreadDays"/> extra days, a fixed function of the fact id (SplitMix64), so facts used together do not age on one day.</summary>
    public static TimeSpan Spread(long factId, int spreadDays)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(spreadDays);
        if (spreadDays == 0)
            return TimeSpan.Zero;
        unchecked
        {
            var z = (ulong)factId + 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return TimeSpan.FromDays((long)(z % (ulong)(spreadDays + 1)));
        }
    }

    public static bool Expired(DateTimeOffset? expiresAt, DateTimeOffset now)
    {
        return expiresAt is { } at && at <= now;
    }

    public static DateTimeOffset LastUse(DateTimeOffset validFrom, params ReadOnlySpan<DateTimeOffset?> uses)
    {
        var last = validFrom;
        foreach (var use in uses)
            if (use is { } at && at > last)
                last = at;
        return last;
    }

    public static bool Unused(DateTimeOffset lastUse, DateTimeOffset now, TimeSpan after)
    {
        return now - lastUse >= after;
    }
}