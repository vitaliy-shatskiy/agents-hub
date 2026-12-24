namespace AgentsHub.Install.Schema;

/// <summary>The task counts of two verified copies, before and after the swap.</summary>
/// <param name="Problem">Null unless the count fell.</param>
public sealed record TaskCountCheck(long Before, long After, string? Problem);
