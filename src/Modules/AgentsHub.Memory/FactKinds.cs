namespace AgentsHub.Memory;

/// <summary>The fact kinds the hub itself reads (<c>Fact.Kind</c>, D99); any other lower-kebab kind is the caller's own.</summary>
public static class FactKinds
{
    /// <summary>A preference marked to stand: every session capsule that sees it shows it first.</summary>
    public const string Standing = "standing";
}
