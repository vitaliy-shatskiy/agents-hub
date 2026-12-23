namespace AgentsHub.Install.FirstInstall;

public sealed record JournalStep(string Step, IReadOnlyList<JournalObject> Objects, bool Done);
