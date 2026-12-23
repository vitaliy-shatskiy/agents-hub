using System.Runtime.Versioning;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>The long-path rule itself: the calls work on either side of 240 characters, so only the form shows it.</summary>
[SupportedOSPlatform("windows")]
public sealed class EntryHandleTests
{
    [Theory]
    [InlineData(@"C:\", 239, @"C:\")]
    [InlineData(@"C:\", 240, @"\\?\C:\")]
    [InlineData(@"\\server\share\", 239, @"\\server\share\")]
    [InlineData(@"\\server\share\", 240, @"\\?\UNC\server\share\")]
    [InlineData(@"\\?\C:\", 240, @"\\?\C:\")]
    [InlineData(@"\\.\C:\", 240, @"\\.\C:\")]
    public void LongForm_AroundTheThreshold_PrefixedFrom240(string start, int length, string expectedStart)
    {
        var name = new string('x', length - start.Length);

        Assert.Equal(expectedStart + name, EntryHandle.LongForm(start + name));
    }
}
