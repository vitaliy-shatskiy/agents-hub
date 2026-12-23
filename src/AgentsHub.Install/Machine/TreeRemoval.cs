namespace AgentsHub.Install.Machine;

/// <summary>What became of a tree that may hold files this program runs from.</summary>
/// <param name="Aside">The directory beside the tree with this program's own files, deleted at the next restart; null when none was in use.</param>
/// <param name="Left">Each file that stays in the tree and why, or why the tree is not gone; empty when it is.</param>
/// <param name="Unscheduled">Why Windows does not delete all of <paramref name="Aside" /> at its next restart; null when it does.</param>
public sealed record TreeRemoval(string? Aside, IReadOnlyList<string> Left, string? Unscheduled = null);
