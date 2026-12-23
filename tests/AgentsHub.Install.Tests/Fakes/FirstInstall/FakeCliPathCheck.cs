using AgentsHub.Install.FirstInstall;

namespace AgentsHub.Install.Tests.Fakes.FirstInstall;

/// <summary>Logged as <c>cli-path check</c>: closed unless a test fails the call.</summary>
internal sealed class FakeCliPathCheck(CallLog log) : ICliPathCheck
{
    public string? Problem(string binDir, string versionDir)
    {
        log.Read($"cli-path check {versionDir}");
        return null;
    }
}
