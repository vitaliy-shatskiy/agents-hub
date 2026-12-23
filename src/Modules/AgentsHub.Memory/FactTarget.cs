namespace AgentsHub.Memory;

/// <summary>
///     Where a new fact would be stored and the live fact of that organisation with the same words (
///     <see cref="IMemoryService.AddTargetAsync" />).
/// </summary>
public sealed record FactTarget(long OrgId, long? Twin);
