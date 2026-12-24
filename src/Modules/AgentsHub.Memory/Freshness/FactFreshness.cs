using AgentsHub.Memory.Domain;

namespace AgentsHub.Memory.Freshness;

/// <summary>A fact's freshness state, one rule for every writer (D95).</summary>
/// <remarks>
/// The stale mark is a set of reasons, one per line, one per source; the fact is stale while one is left. A source clears only its own,
/// a verification clears all. Only changes are written, so an unchanged state logs nothing.
/// </remarks>
internal static class FactFreshness
{
    /// <summary>Replaces reasons from a stricter organisation's fact: their words are that organisation's data.</summary>
    public const string CarriedFromStricter = "carried from a stricter card";

    /// <summary>Empty when fresh; an older stale row without a reason has one empty reason.</summary>
    public static List<string> Reasons(Fact fact)
    {
        return !fact.IsStale ? [] : fact.StaleReason is { Length: > 0 } text ? [.. text.Split('\n')] : [""];
    }

    /// <summary>False when already held. A check's reason replaces the one that check holds.</summary>
    public static bool Add(Fact fact, string reason, DateTimeOffset now)
    {
        var line = reason.ReplaceLineEndings(" ");
        var reasons = Reasons(fact);
        if (reasons.Contains(line, StringComparer.Ordinal))
            return false;
        var at = fact.IsStale ? fact.StaleAt ?? now : now;
        var held = CheckKey(line) is { } key ? reasons.FindIndex(r => r.StartsWith(key, StringComparison.Ordinal)) : -1;
        if (held >= 0)
            reasons[held] = line;
        else
            reasons.Add(line);
        Set(fact, [.. reasons.Where(r => r.Length > 0)], at);
        return true;
    }

    /// <summary>The prefix naming the check a reason came from (<c>check &lt;id&gt;: </c>); null for any other source.</summary>
    private static string? CheckKey(string line)
    {
        if (!line.StartsWith(MemoryService.CheckMark, StringComparison.Ordinal))
            return null;
        var end = line.IndexOf(": ", MemoryService.CheckMark.Length, StringComparison.Ordinal);
        return end < 0 ? null : line[..(end + 2)];
    }

    /// <summary>False when the fact held none of them.</summary>
    public static bool Remove(Fact fact, Func<string, bool> mine)
    {
        var reasons = Reasons(fact);
        var left = reasons.Where(r => !mine(r)).ToList();
        if (left.Count == reasons.Count)
            return false;
        Set(fact, left, fact.StaleAt);
        return true;
    }

    /// <summary>Carries freshness state to a fact that stands for another (split, merge, edit). False when nothing was added.</summary>
    /// <remarks>
    /// Checks and triggers never travel from a stricter organisation's fact. An edit's successor gets no verification, so its check is
    /// due at once. A merge keeps the kept fact's own expiry.
    /// </remarks>
    public static bool Carry(Fact from, Fact to, bool fromStricter = false, bool edit = false, bool merge = false)
    {
        var changed = CarryReasons(from, to, fromStricter);
        if (to.Kind is null && from.Kind is not null)
            (to.Kind, changed) = (from.Kind, true);
        if (!merge && to.ExpiresAt is null && from.ExpiresAt is not null)
            (to.ExpiresAt, changed) = (from.ExpiresAt, true);
        if (!fromStricter && to.CheckId is null && from.CheckId is not null)
            (to.CheckId, to.CheckArgs, to.CheckedAt, changed) = (from.CheckId, from.CheckArgs, from.CheckedAt, true);
        else if (!fromStricter && MemoryService.SameCheck(to.CheckId, to.CheckArgs, from.CheckId, from.CheckArgs) &&
                 from.CheckedAt > (to.CheckedAt ?? DateTimeOffset.MinValue))
            (to.CheckedAt, changed) = (from.CheckedAt, true);
        if (!fromStricter && to.TriggerTool is null && from.TriggerTool is not null)
            (to.TriggerTool, to.TriggerMatch, to.TriggerSubagents, changed) =
                (from.TriggerTool, from.TriggerMatch, from.TriggerSubagents, true);
        if (!edit && to.VerifiedAt is null && from.VerifiedAt is not null)
            (to.VerifiedAt, changed) = (from.VerifiedAt, true);
        // an unexamined source change carries over, but not to a new wording and not from a stricter organisation (it names its facts)
        if (!edit && !fromStricter && to.SourceChanged is null && from.SourceChanged is not null)
            (to.SourceChanged, to.SourceChangedAt, changed) = (from.SourceChanged, from.SourceChangedAt, true);
        return changed;
    }

    /// <summary>An edit, split or merge is not a verification: the reasons move with the fact. False when already held.</summary>
    /// <remarks>From a stricter organisation only <see cref="CarriedFromStricter"/> travels.</remarks>
    public static bool CarryReasons(Fact from, Fact to, bool fromStricter = false)
    {
        var reasons = Reasons(to);
        var carried = fromStricter ? from.IsStale ? [CarriedFromStricter] : [] : Reasons(from);
        var added = carried.Where(r => !reasons.Contains(r, StringComparer.Ordinal)).ToList();
        if (added.Count == 0)
            return false;
        var at = (from.StaleAt, to.IsStale ? to.StaleAt : null) switch
        {
            ({ } a, { } b) => a < b ? a : b,
            var (a, b) => a ?? b
        };
        Set(to, [.. reasons.Where(r => r.Length > 0), .. added], at);
        return true;
    }

    private static void Set(Fact fact, List<string> reasons, DateTimeOffset? at)
    {
        if (reasons.Count == 0)
            (fact.IsStale, fact.StaleReason, fact.StaleAt) = (false, null, null);
        else
            (fact.IsStale, fact.StaleReason, fact.StaleAt) = (true, string.Join('\n', reasons), at);
    }
}