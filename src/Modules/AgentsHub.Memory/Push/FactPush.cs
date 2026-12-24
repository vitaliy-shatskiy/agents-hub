using AgentsHub.Storage;
using AgentsHub.Ubt;

namespace AgentsHub.Memory.Push;

/// <summary>The push budget per turn and per hook call, in facts and characters (D98).</summary>
public sealed record PushBudget(
    int FactsPerTurn = 5,
    int CharsPerTurn = 1000,
    int FactsPerCall = 3,
    int CharsPerCall = 600)
{
    public static PushBudget Default { get; } = new();
}

/// <summary>
///     What the agent just touched. The turn is the session's current one (<see cref="IFactPush.NextTurnAsync" />), or a
///     new one
///     when <see cref="StartsTurn" />; the project comes from <see cref="Cwd" />, so a work fact reaches only sessions of
///     its
///     organisation's projects.
/// </summary>
public sealed record PushQuery(
    string SessionKey,
    string Cwd,
    IReadOnlyList<string> Paths,
    IReadOnlyList<string> TaskIds,
    IReadOnlyList<string> Words)
{
    /// <summary>Starts the session's next turn in the same write, even when nothing is pushed or the call is cancelled.</summary>
    public bool StartsTurn { get; init; }

    /// <summary>Facts the session just named: counted as used if they were sent to it before.</summary>
    public IReadOnlyList<long> FactRefs { get; init; } = [];

    /// <summary>The goal the prompt offers, one bounded line; read only with <see cref="StartsTurn"/>. User text, kept with the turn.</summary>
    public string? Goal { get; init; }

    /// <summary><see cref="Goal" /> comes from <c>/goal</c>: it replaces the goal the session has.</summary>
    public bool GoalReplaces { get; init; }

    /// <summary>The caller confirms with <see cref="IFactPush.Delivered"/> that the lines arrived; until then the push records no fact.</summary>
    public bool Acks { get; init; }

    /// <summary>The prompt, the query of the push by meaning; null = none.</summary>
    public string? Prompt { get; init; }

    /// <summary>The tool about to run: facts whose rule trigger matches it and <see cref="ToolInput"/> are pushed.</summary>
    public string? Tool { get; init; }

    /// <summary>The tool call's arguments as the hook sends them: the string values of its input, one per line, bounded.</summary>
    public string? ToolInput { get; init; }

    /// <summary>The directory the project is found from (the main checkout of a linked worktree); null = <see cref="Cwd"/>.</summary>
    public string? ProjectDir { get; init; }

    public string ProjectDirectory => string.IsNullOrWhiteSpace(ProjectDir) ? Cwd : ProjectDir;
}

/// <summary>The facts of a brief: the named ones, those linked to its paths and task ids, then <paramref name="Found"/>, within budget.</summary>
public sealed record PackQuery(
    string Cwd,
    IReadOnlyList<string> Paths,
    IReadOnlyList<string> TaskIds,
    IReadOnlyList<long> FactRefs,
    IReadOnlyList<long> Found,
    int BudgetChars)
{
    /// <summary>
    ///     Only facts whose organisation has this class (<c>personal</c> or <c>work</c>; <c>public</c> matches
    ///     none); null = every class.
    /// </summary>
    public string? Class { get; init; }

    /// <summary>A subagent's push session: facts already sent are left out and the pack is held for acknowledgement. Null: nothing is recorded.</summary>
    public string? SessionKey { get; init; }

    /// <summary>As <see cref="PushQuery.ProjectDir"/>.</summary>
    public string? ProjectDir { get; init; }

    public string ProjectDirectory => string.IsNullOrWhiteSpace(ProjectDir) ? Cwd : ProjectDir;
}

/// <summary>A fact of a pack; its class is its organisation's.</summary>
public sealed record PackedFact(long Id, string DisplayId, string Class, string Anchor);

/// <summary>
///     The TOON table <c>facts[N]{id,class,text,why}</c> and the line naming what was cut or left out, within the
///     budget.
/// </summary>
public sealed record PackResult(string Text, IReadOnlyList<PackedFact> Facts, bool Truncated)
{
    public long PushId { get; init; }
}

/// <summary>The fact nearest in meaning to a text; Search implements it, where the vectors live.</summary>
public interface IFactMeaning
{
    /// <summary>The visible fact nearest to <paramref name="text"/> and its cosine; null without a model or vector.</summary>
    Task<(long FactId, double Score)?> NearestAsync(string text, ProjectView? project, CancellationToken ct);
}

/// <summary><c>Text</c>: the fact table, a line naming what was cut or left out, and the find hint; empty when nothing qualifies.</summary>
public sealed record PushResult(string Text, IReadOnlyList<long> FactIds, bool Truncated)
{
    /// <summary>The facts the find hint names: pointed at, not pushed.</summary>
    public IReadOnlyList<long> HintIds { get; init; } = [];

    /// <summary>The session's goal when this turn prints it again, else null. Not part of <see cref="Text"/>, but counted in the budgets.</summary>
    public string? Goal { get; init; }

    /// <summary>What an acknowledging caller confirms after printing; 0 when nothing waits.</summary>
    public long PushId { get; init; }
}

/// <summary>Facts pushed on events (D98), each at most once per session until its context is compacted, within <see cref="PushBudget"/>.</summary>
public interface IFactPush
{
    Task<int> NextTurnAsync(string sessionKey, ChangeContext ctx, CancellationToken ct);

    /// <summary>The context was compacted: starts the next epoch, so every fact may be sent again, and drops held pushes. Returns the epoch.</summary>
    Task<int> NewEpochAsync(string sessionKey, ChangeContext ctx, CancellationToken ct);

    Task<PushResult> PushAsync(PushQuery query, ChangeContext ctx, CancellationToken ct);

    /// <summary>The session named these facts: marks the sent ones referenced and counts the use. Returns how many.</summary>
    Task<int> UsedAsync(string sessionKey, IReadOnlyList<long> factIds, ChangeContext ctx, CancellationToken ct);

    /// <summary>The caller printed the held push: it no longer expires. False when not held, and then nothing is recorded. Never waits.</summary>
    bool Delivered(string sessionKey, long pushId);

    /// <summary>Records a delivered push and lets go of it, also when the write fails (its facts stay pushable). Returns the facts recorded.</summary>
    Task<int> RecordAsync(string sessionKey, long pushId, ChangeContext ctx, CancellationToken ct);

    /// <summary>The fact pack of a brief; with a session key it is held until <see cref="Delivered"/> and <see cref="RecordAsync"/>.</summary>
    Task<PackResult> PackAsync(PackQuery query, CancellationToken ct);
}