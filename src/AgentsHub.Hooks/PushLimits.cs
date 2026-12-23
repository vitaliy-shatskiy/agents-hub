namespace AgentsHub.Hooks;

/// <summary>
///     What one hook call may add to the context (D98, D58): the hub's <c>PushBudget.Default</c> per call. The hub cuts its
///     reply to this; a reply over it is neither printed, cut nor acknowledged, so the hub records none of it.
/// </summary>
public static class PushLimits
{
    public const int FactsPerCall = 3;

    public const int CharsPerCall = 600;

    /// <summary>The lines the hub may add after the table: what it cut or left out, and the find hint.</summary>
    public const int NoteLines = 2;

    /// <summary>
    ///     Whether <paramref name="text" /> - one TOON table (a header line, then a line per fact) and at most
    ///     <see cref="NoteLines" /> lines after it - is within the call's budget.
    /// </summary>
    public static bool Fits(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length <= CharsPerCall && text.AsSpan().TrimEnd('\n').Count('\n') <= FactsPerCall + NoteLines;
    }

    /// <summary>
    ///     Whether <paramref name="text" /> and the goal line <paramref name="goal" /> ahead of it (empty = none) are within
    ///     the call's budget together, the goal's line end counted.
    /// </summary>
    public static bool Fits(string text, string goal)
    {
        ArgumentNullException.ThrowIfNull(goal);
        return Fits(text) && (goal.Length == 0 || (!goal.Contains('\n', StringComparison.Ordinal) &&
                                                   goal.Length + 1 + text.Length <= CharsPerCall));
    }
}