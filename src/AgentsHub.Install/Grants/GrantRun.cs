namespace AgentsHub.Install.Grants;

/// <summary>A null failure means the run did not fail.</summary>
public sealed record GrantRun(IReadOnlyList<string> Lines, string? Failure)
{
    public bool Failed => Failure is not null;
}
