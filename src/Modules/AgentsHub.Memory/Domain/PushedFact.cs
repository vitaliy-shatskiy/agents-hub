namespace AgentsHub.Memory.Domain;

/// <summary>A fact pushed into a session, never pushed to it again (D98). Session state, so not in the change log.</summary>
public sealed class PushedFact
{
    public long Id { get; set; }
    public string SessionKey { get; set; } = "";
    public long FactId { get; set; }
    public int Turn { get; set; }

    /// <summary>
    ///     The session's push epoch it went out in (<see cref="PushTurn.Epoch" />): only the current epoch's rows
    ///     withhold a fact.
    /// </summary>
    public int Epoch { get; set; }

    public DateTimeOffset PushedAt { get; set; }

    /// <summary>What brought the fact in: <c>path</c>, <c>task</c>, <c>word</c> or <c>meaning</c>; null on older rows.</summary>
    public string? Anchor { get; set; }

    /// <summary>When the session first named the fact after the push; null while it has not.</summary>
    public DateTimeOffset? ReferencedAt { get; set; }
}

/// <summary>A fact the prompt push pointed a session at by title only: it stays pushable whole and is not hinted again.</summary>
public sealed class HintedFact
{
    public long Id { get; set; }
    public string SessionKey { get; set; } = "";
    public long FactId { get; set; }
    public int Turn { get; set; }

    public int Epoch { get; set; }

    public DateTimeOffset HintedAt { get; set; }

    public DateTimeOffset? ReferencedAt { get; set; }
}

/// <summary>How often a fact was pushed or hinted and how often a session then named it. Not in the change log.</summary>
public sealed class FactUsage
{
    public long FactId { get; set; }
    public int PushCount { get; set; }
    public int HintCount { get; set; }

    /// <summary>Pushes that cut the fact, giving a reason to open it; a fact pushed whole is not counted toward ignored.</summary>
    public int CutCount { get; set; }

    /// <summary>Sessions that named the fact after it was pushed or hinted to them, once per session.</summary>
    public int UseCount { get; set; }

    public DateTimeOffset? LastPushedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
}

/// <summary>What a session's current turn has already received (D98).</summary>
public sealed class PushTurn
{
    public long Id { get; set; }
    public string SessionKey { get; set; } = "";

    public int Turn { get; set; }

    public int FactsSent { get; set; }
    public int CharsSent { get; set; }

    /// <summary>Counts the session's compactions: a fact pushed in an earlier epoch goes to the session once more.</summary>
    public int Epoch { get; set; }

    /// <summary>The session's goal: its first prompt or latest <c>/goal</c>. User text: kept in this row only, never logged, shown or exported.</summary>
    public string? Goal { get; set; }

    /// <summary>The goal line was given to a prompt and nobody has said it was printed: it is due on the next prompt.</summary>
    public bool GoalOwed { get; set; }
}