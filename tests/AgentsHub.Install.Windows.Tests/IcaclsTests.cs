using System.Runtime.Versioning;
using AgentsHub.TestSupport;
using Xunit.Sdk;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>The icacls helper on a child that hangs with its streams open.</summary>
[SupportedOSPlatform("windows")]
[Trait("Category", "Integration")] // starts ping.exe
public sealed class IcaclsTests
{
    // the helper returns only once the child has exited: a ping of two minutes that is not killed outlives the hang guard
    [Fact]
    public async Task RunToEnd_ChildOutlivesTheTimeout_KilledAndFailed()
    {
        var ping = Path.Join(Environment.SystemDirectory, "ping.exe");
        var ct = TestContext.Current.CancellationToken;
        var run = Task.Run(() => Icacls.RunToEndAsync(ping, ["-n", "120", "127.0.0.1"], TimeSpan.Zero), ct);

        var thrown = await Assert.ThrowsAnyAsync<XunitException>(() => run.WaitAsync(TestTimeouts.Hang, ct));

        Assert.Contains("hangs", thrown.Message, StringComparison.Ordinal);
    }
}
