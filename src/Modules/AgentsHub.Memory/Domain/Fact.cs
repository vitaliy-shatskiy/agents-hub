using AgentsHub.Storage;

namespace AgentsHub.Memory.Domain;

/// <summary>An atomic fact (<c>mem_Fact</c>, D33): typed, dated, sourced; retired by <see cref="ValidTo"/>, never deleted. A text change writes a new fact.</summary>
[LogEntity("fact")]
public sealed class Fact : ILogged, IOrgScoped
{
    /// <summary>Null = visible wherever its cards are visible.</summary>
    public long? ProjectId { get; set; }

    public FactType Type { get; set; }

    /// <summary>An optional finer kind (D99), lower-kebab.</summary>
    public string? Kind { get; set; }

    /// <summary>The fact's text without list marker or indentation, lines joined by <c>\n</c>.</summary>
    public string Text { get; set; } = "";

    /// <summary>The text of a <c>**Why:**</c> line that belongs to this fact, without its lead (D91).</summary>
    public string? Why { get; set; }

    /// <summary>The text of a <c>**How to apply:**</c> line that belongs to this fact, without its lead (D91).</summary>
    public string? HowToApply { get; set; }

    /// <summary>SHA-256 of the normalised text, why and how: facts equal by it (within organisation, type and open or closed) merge (D96).</summary>
    public string NormalizedHash { get; set; } = "";

    public DateTimeOffset ValidFrom { get; set; }

    /// <summary>Set when retired, superseded or imported from an archived card (D94).</summary>
    public DateTimeOffset? ValidTo { get; set; }

    /// <summary><c>card</c>, <c>agent</c>, <c>owner</c> or <c>import</c>.</summary>
    public string SourceKind { get; set; } = "";

    /// <summary>The card's real path, the session, or another reference of <see cref="SourceKind" />.</summary>
    public string? SourceRef { get; set; }

    public long? SupersedesId { get; set; }

    /// <summary>Why the fact was retired (<c>aghub fact retire --reason</c>, or <c>merged into F-n</c>); null while live.</summary>
    public string? RetireReason { get; set; }

    /// <summary>
    ///     The fact this one was merged into by <c>IMemoryService.MergeFactsAsync</c> (D96); null otherwise. The kept fact's
    ///     own
    ///     <see cref="SupersedesId" /> is left alone, so a merge never cuts its supersede chain.
    /// </summary>
    public long? MergedIntoId { get; set; }

    public DateTimeOffset? VerifiedAt { get; set; }

    /// <summary>When the registered check last held; a manual verification never moves it, so an overdue check still shows (D143). Null = never.</summary>
    public DateTimeOffset? CheckedAt { get; set; }

    /// <summary>An id in the check registry, never command text.</summary>
    public string? CheckId { get; set; }

    /// <summary>JSON arguments of <see cref="CheckId" />, validated by the check.</summary>
    public string? CheckArgs { get; set; }

    /// <summary>The rule trigger: a regex of tool names (<c>Bash|PowerShell</c>); null = no trigger. Set together with <see cref="TriggerMatch"/>.</summary>
    public string? TriggerTool { get; set; }

    /// <summary>A regex over the tool's arguments: the fact is pushed at the call it finds.</summary>
    public string? TriggerMatch { get; set; }

    /// <summary>Whether the rule trigger also fires in subagents.</summary>
    public bool TriggerSubagents { get; set; }

    /// <summary>From this time pushes and the capsule show the fact with <c>check:</c>. Never retires it. Null = no expiry.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>Named facts that changed since, one line each ("F-12 changed"). Cleared by a new wording or a verification.</summary>
    public string? SourceChanged { get; set; }

    public DateTimeOffset? SourceChangedAt { get; set; }

    public bool IsStale { get; set; }
    public string? StaleReason { get; set; }
    public DateTimeOffset? StaleAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public long Id { get; set; }
    public long Revision { get; set; }

    /// <summary>The strictest data class of the cards that hold it; facts of different organisations never merge (D96).</summary>
    public long OrgId { get; set; }
}