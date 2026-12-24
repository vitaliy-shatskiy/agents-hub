using AgentsHub.Storage;

namespace AgentsHub.Memory.Freshness;

/// <summary>The result of a registered check.</summary>
/// <param name="Holds">False marks the fact stale with <paramref name="Detail"/>, when <c>Ran</c>.</param>
public sealed record CheckOutcome(bool Holds, string Detail)
{
    /// <summary>False: the check could not look. It says nothing about the fact: neither stale nor verified.</summary>
    public bool Ran { get; init; } = true;

    public static CheckOutcome DidNotRun(string detail)
    {
        return new CheckOutcome(false, detail) { Ran = false };
    }
}

/// <summary>A check compiled into the hub (D95), taking JSON arguments from the fact. It never runs command text from an agent.</summary>
public interface ICheck
{
    /// <summary>Lower-kebab, unique in the registry.</summary>
    string Id { get; }

    /// <summary>
    ///     Null when <paramref name="argsJson" /> is valid for this check, else why not; a fact with invalid arguments is
    ///     refused.
    /// </summary>
    string? Validate(string? argsJson);

    Task<CheckOutcome> RunAsync(string? argsJson, CancellationToken ct);
}

public interface ICheckRegistry
{
    IReadOnlyList<string> Ids { get; }
    ICheck? Find(string id);
}

public interface IFactChecks
{
    Task<CheckOutcome> RunCheckAsync(FactRef fact, ChangeContext ctx, CancellationToken ct);

    /// <summary>Runs the check of every live fact not verified within <paramref name="olderThan"/>.</summary>
    Task<CheckRunCounts> RunDueAsync(TimeSpan olderThan, ChangeContext ctx, CancellationToken ct);
}

public sealed record CheckRunCounts(int Ran, int DidNotRun);