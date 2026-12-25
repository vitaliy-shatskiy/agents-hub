using System.IO.Pipes;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>Which git the hub starts, and how it opens a file it hands to git.</summary>
public sealed class GitProcessTests
{
    /// <summary>git 2.45 or later is started (GIT_NO_LAZY_FETCH); an answer that names no version is refused.</summary>
    [Theory]
    [InlineData("git version 2.54.0.windows.1", true)]
    [InlineData("git version 2.45.0\n", true)]
    [InlineData("git version 3.0.0", true)]
    [InlineData("git version 2.44.2", false)]
    [InlineData("git version 1.99.9", false)]
    [InlineData("hub version 9.9", false)]
    public void VersionProblem_245OrLater_IsStarted(string answer, bool started)
    {
        Assert.Equal(started, GitProcess.VersionProblem("git", answer) is null);
    }

    /// <summary>A git to start needs a scratch folder with a full path: without one it is not used.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("relative")]
    public void Options_NoFullScratchPath_AProblem(string? scratch)
    {
        var git = Environment.ProcessPath; // any existing program: only the path is looked at
        Assert.Null(new GitOptions(git, Path.GetTempPath()).Problem()); // control

        Assert.NotNull(new GitOptions(git, scratch).Problem());
    }

    /// <summary>A named pipe answering the hub's open gets an anonymous token only (SECURITY_SQOS_PRESENT).</summary>
    [Fact]
    public async Task OpenRaw_APipeAnswers_HoldsAnAnonymousToken()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("named pipes and impersonation are Windows'");
        var ct = TestContext.Current.CancellationToken;
        var name = "aghub-sqos-" + Guid.NewGuid().ToString("N");
        using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1);
        var connected = server.WaitForConnectionAsync(ct);
        using var client = SourceHistory.OpenRaw($@"\\.\pipe\{name}");
        Assert.False(client.IsInvalid);
        await connected.WaitAsync(TestTimeouts.Hang, ct);

        var refused = Assert.ThrowsAny<IOException>(() => server.GetImpersonationUserName());

        Assert.Equal(1347, refused.HResult & 0xFFFF); // ERROR_CANT_OPEN_ANONYMOUS
    }
}
