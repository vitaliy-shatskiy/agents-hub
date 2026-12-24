namespace AgentsHub.Storage;

/// <summary>Provenance of one write, copied onto every <c>log_Change</c> row it produces.</summary>
/// <param name="IdempotencyKey">When set, a repeated write with the same key returns the first result without running again.</param>
public sealed record ChangeContext(
    string? Session,
    string? Account,
    string? Model,
    string? Agent,
    long? Tokens,
    string? IdempotencyKey = null)
{
    public static ChangeContext Owner { get; } = new(null, null, null, "owner", null);
    public static ChangeContext Hub { get; } = new(null, null, null, "hub", null);
}