namespace AgentsHub.Core.Graphql;

/// <param name="Outcome"><c>ok</c>, <c>failed</c> or <c>skipped</c> (no verified copy yet).</param>
/// <param name="Reason">A failed test's problems, a skipped one's reason, a passed one's task count.</param>
/// <param name="LastOkAt">The last passed test; null when none passed.</param>
public sealed record RestoreTestState(DateTimeOffset At, string Outcome, string? Reason, DateTimeOffset? LastOkAt);
