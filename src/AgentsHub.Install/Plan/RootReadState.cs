namespace AgentsHub.Install.Plan;

/// <summary>A memory root as the grant plan judged it.</summary>
/// <param name="Readable">The hub account reads it today.</param>
/// <param name="Refusal">Why its grant is refused; it blocks the run when the root exists.</param>
/// <param name="LinkLines">One line per link inside it.</param>
public sealed record RootReadState(int Index, bool Readable, string? Refusal, IReadOnlyList<string> LinkLines);
