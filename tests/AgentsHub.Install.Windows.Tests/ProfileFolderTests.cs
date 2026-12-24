using System.Runtime.Versioning;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>Which profile folders belong to a removed account of a name; a person's folder is never one.</summary>
[SupportedOSPlatform("windows")]
public sealed class ProfileFolderTests
{
    [Theory]
    [InlineData("aghub", true)]
    [InlineData("AGHUB", true)]
    [InlineData("aghub.PC1", true)]
    [InlineData("aghub.PC1.000", true)]
    [InlineData("aghub.CORP", false)]
    [InlineData("aghub.PC12", false)]
    [InlineData("aghubert", false)]
    [InlineData("owner", false)]
    public void IsProfileFolder_NamesWindowsGives_OnlyThisPcs(string folder, bool expected)
    {
        Assert.Equal(expected, WindowsAccounts.IsProfileFolder(folder, "aghub", "PC1"));
    }
}
