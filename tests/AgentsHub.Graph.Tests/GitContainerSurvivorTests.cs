using System.Runtime.Versioning;

namespace AgentsHub.Graph.Tests;

/// <summary>Each survivor is named with its start and its parent's: a parent started after its child is a reused id.</summary>
[SupportedOSPlatform("windows")]
public sealed class GitContainerSurvivorTests
{
    private static readonly DateTime At = new(2026, 11, 19, 21, 40, 12, 345, DateTimeKind.Local);

    [Fact]
    public void Survivor_LiveParent_NamesBothStarts()
    {
        var text = GitContainerTests.Survivor(64384, "git", At, 7904, "svchost", At.AddSeconds(5));

        Assert.Equal("64384 git started 21:40:12.345 (parent 7904 svchost started 21:40:17.345)", text);
    }

    [Fact]
    public void Survivor_ParentEnded_SaysEnded()
    {
        Assert.Equal("5 ? start unknown (parent 6 ended)", GitContainerTests.Survivor(5, "", null, 6, "", null));
    }

    [Fact]
    public void Survivor_NoParentInSnapshot_SaysUnknown()
    {
        Assert.Equal("5 git started 21:40:12.345 (parent unknown)",
            GitContainerTests.Survivor(5, "git", At, null, null, null));
    }
}
