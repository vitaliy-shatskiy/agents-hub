using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>Each configured repository once, whatever its spelling (trailing separator, case).</summary>
public sealed class ConfiguredRepositoriesTests
{
    [Fact]
    public void Distinct_TrailingSeparatorAndCase_OneRepository()
    {
        var repositories = ConfiguredRepositories.Distinct([@"C:\r", @"C:\r\", @"c:\R", null]);

        Assert.Equal([@"C:\r"], repositories);
    }

    [Fact]
    public void Distinct_NotAFullPath_KeptAsWritten()
    {
        var repositories = ConfiguredRepositories.Distinct([@"r\", @"C:\a\..\b"]);

        Assert.Equal([@"r\", @"C:\b"], repositories);
    }
}
