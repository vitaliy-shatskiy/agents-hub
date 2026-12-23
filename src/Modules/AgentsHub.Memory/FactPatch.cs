namespace AgentsHub.Memory;

/// <summary>A change to a fact: null = unchanged, empty string = clear. A new text, why or how writes a superseding fact.</summary>
/// <remarks><c>ExpiresAt</c> sets the expiry, <c>NoExpiry</c> clears it; never both.</remarks>
public sealed record FactPatch(
    string? Text = null,
    string? Why = null,
    string? HowToApply = null,
    string? Kind = null,
    string? CheckId = null,
    string? CheckArgs = null,
    DateTimeOffset? ExpiresAt = null,
    bool NoExpiry = false)
{
    /// <summary>Changed in place; an empty string clears the trigger.</summary>
    public string? TriggerTool { get; init; }

    /// <summary>Given alone, replaces the match of the existing trigger.</summary>
    public string? TriggerMatch { get; init; }

    /// <summary>Changed in place; null = unchanged.</summary>
    public bool? TriggerSubagents { get; init; }
}
