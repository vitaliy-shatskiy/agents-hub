namespace AgentsHub.EndToEnd.Tests;

/// <summary>A test's own organisation and project on a <see cref="SharedMemoryHub" />.</summary>
public sealed record TestProject(string Key, string Org, long OrgId, long Id, string Repo)
{
    public object Scope => new { project = Key };
}
