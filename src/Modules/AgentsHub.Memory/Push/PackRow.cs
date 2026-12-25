namespace AgentsHub.Memory.Push;

/// <summary>A fact offered to a pack. <c>Cut</c>: its text is already shortened.</summary>
internal sealed record PackRow(string Id, string Class, string Text, string? Why, bool Cut);
