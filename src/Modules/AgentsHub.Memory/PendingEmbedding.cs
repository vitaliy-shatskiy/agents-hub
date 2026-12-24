namespace AgentsHub.Memory;

public sealed record PendingEmbedding(long FactId, string Text, string TextHash);
