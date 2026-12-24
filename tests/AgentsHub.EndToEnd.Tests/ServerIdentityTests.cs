using System.Runtime.Versioning;
using System.Security.Principal;
using AgentsHub.Contracts.Security;

namespace AgentsHub.EndToEnd.Tests;

/// <summary>Which pipe a client takes for the service's.</summary>
[SupportedOSPlatform("windows")]
public sealed class ServerIdentityTests
{
    [Fact]
    public void IsServicePipe_SwapPipe_OnlyWhileRegistered()
    {
        string[] swapping = ["Hub__PipeName=p", "Hub__Swap=abc"];
        Assert.True(ServerIdentity.IsServicePipe("p", swapping));
        Assert.True(ServerIdentity.IsServicePipe(SwapPipe.Name("p", "abc"), swapping));
        Assert.False(ServerIdentity.IsServicePipe(SwapPipe.Name("p", "xyz"), swapping));
        Assert.False(ServerIdentity.IsServicePipe(SwapPipe.Name("p", "abc"), ["Hub__PipeName=p"]));
        Assert.Equal("p.swap-abc",
            SwapPipe.Name("p", "abc")); // the installer's Get-SwapPipeName test pins the same string
    }

    [Fact]
    public void ExpectedSid_SwapPipeWhileRegistered_IsTheServiceAccount()
    {
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        Assert.Equal(system,
            ServerIdentity.ExpectedSid(SwapPipe.Name("p", "abc"), ["Hub__PipeName=p", "Hub__Swap=abc"], "LocalSystem"));
        Assert.Equal(WindowsIdentity.GetCurrent().User,
            ServerIdentity.ExpectedSid(SwapPipe.Name("p", "abc"), ["Hub__PipeName=p"], "LocalSystem"));
    }
}
