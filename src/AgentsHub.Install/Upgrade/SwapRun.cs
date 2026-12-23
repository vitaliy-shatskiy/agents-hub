namespace AgentsHub.Install.Upgrade;

public sealed record SwapRun(SwapOutcome Outcome, bool Running, Serving Serving, string? Failure, IReadOnlyList<string> Lines);
