using System.Text;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary>Each hook verb's work per run (rpcs received, git processes started) equals its golden in <see cref="WorkGoldens" />. Git is counted at the process seam; none runs.</summary>
public sealed class HookWorkCounterTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-counters-").FullName;

    public static TheoryData<string, string> Verbs => new()
    {
        { "session-start", "session-start-up" },
        { "prompt", "prompt-push" },
        { "pre-tool", "pre-tool-push" },
        { "post-tool", "post-tool-memory-write" },
        { "end", "end" },
        { "subagent-start", "subagent-start" }
    };

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    [Theory]
    [MemberData(nameof(Verbs))]
    public async Task Hook_RpcsAndGitStarts_EqualTheirGoldens(string verb, string parityCase)
    {
        var hub = new FakeHub();
        // a git on PATH for the session start to find; the seam below never starts it
        var bin = Directory.CreateDirectory(Path.Combine(_root, "bin")).FullName;
        await File.WriteAllTextAsync(Path.Combine(bin, OperatingSystem.IsWindows() ? "git.exe" : "git"), "",
            TestContext.Current.CancellationToken);
        hub.Env["PATH"] = bin;
        var (arranged, stdin) = await HookParityCases.ArrangeAsync(parityCase, hub, _root,
            TestContext.Current.CancellationToken);
        var gitStarts = 0;
        var host = new HookHost(TextWriter.Null, TextWriter.Null, n => hub.Env.GetValueOrDefault(n), () => hub)
        {
            // a finished run (exit 0, nothing printed): the verb goes on past each start, so a later start is counted too
            RunProcess = (_, _) =>
            {
                Interlocked.Increment(ref gitStarts);
                return Task.FromResult(new ProcessRun(0, ""));
            }
        };
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(stdin));

        await HookCommand.RunAsync([arranged], input, host, TestContext.Current.CancellationToken);

        Assert.Equal(verb, arranged);
        Assert.Empty(new[]
        {
            WorkGoldens.Problem($"hook {verb}: rpcs", hub.Calls.Count),
            WorkGoldens.Problem($"hook {verb}: git starts", gitStarts)
        }.OfType<string>());
    }
}
