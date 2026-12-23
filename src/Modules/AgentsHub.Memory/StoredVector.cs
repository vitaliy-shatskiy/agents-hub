namespace AgentsHub.Memory;

public sealed record StoredVector(long FactId, long OrgId, ReadOnlyMemory<float> Vector);
