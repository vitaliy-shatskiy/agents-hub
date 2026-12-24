using System.Diagnostics;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary>The memory card path the post-tool hook sends: a path through a junction goes as its real path; one that cannot be resolved in the budget or is off a fixed local drive goes as given.</summary>
public sealed class MemoryCardPathsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("aghub-cardpath-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        TempDirs.DeleteTree(_root);
    }

    /// <summary>A junction on Windows (no privilege needed), a symbolic link elsewhere.</summary>
    internal static void Junction(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        var start = new ProcessStartInfo("cmd.exe")
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in (string[])["/c", "mklink", "/J", link, target])
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var said = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"mklink /J {link} {target}: {said}");
    }

    private static string Unreached(string path)
    {
        throw new InvalidOperationException($"resolved {path}");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ResolveAsync_ThroughAProfileJunction_TheRealPath()
    {
        var real = Directory.CreateDirectory(Path.Combine(_root, "work", "projects", "C--x", "memory")).FullName;
        Directory.CreateDirectory(Path.Combine(_root, "personal"));
        Junction(Path.Combine(_root, "personal", "projects"), Path.Combine(_root, "work", "projects"));

        var sent = await MemoryCardPaths.ResolveAsync(
            Path.Combine(_root, "personal", "projects", "C--x", "memory", "card.md"), Ct);

        Assert.Equal(Path.Combine(real, "card.md"), sent, OperatingSystem.IsWindows());
    }

    [Fact]
    public async Task ResolveAsync_NoLink_Unchanged()
    {
        var path = Path.Combine(_root, "work", "memory", "card.md");

        Assert.Equal(path, await MemoryCardPaths.ResolveAsync(path, Ct));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ResolveAsync_JunctionCycle_AsGiven()
    {
        var a = Path.Combine(_root, "loopA");
        var b = Path.Combine(_root, "loopB");
        Junction(b, a);
        Junction(a, b);
        var path = Path.Combine(a, "memory", "card.md");

        Assert.Equal(path, await MemoryCardPaths.ResolveAsync(path, Ct));
    }

    [Fact]
    public async Task ResolveAsync_AccessDeniedOrIoError_AsGiven()
    {
        var path = Path.Combine(_root, "memory", "card.md");

        var denied = await MemoryCardPaths.ResolveAsync(path,
            p => throw new UnauthorizedAccessException($"Access to the path '{p}' is denied."), Ct);
        var io = await MemoryCardPaths.ResolveAsync(path, p => throw new IOException($"{p}: more than 40 links"), Ct);

        Assert.Equal((path, path), (denied, io));
    }

    /// <summary>A share or a <c>\\?\</c> path is never resolved: an unreachable server answers only after seconds.</summary>
    [Fact]
    public async Task ResolveAsync_UncOrDevicePath_NotResolved()
    {
        string[] paths =
        [
            @"\\server\share\projects\C--x\memory\card.md", @"\\?\UNC\server\share\memory\card.md",
            @"\\?\C:\x\memory\card.md"
        ];

        foreach (var path in paths)
            Assert.Equal(path, await MemoryCardPaths.ResolveAsync(path, Unreached, Ct));
    }

    [Fact]
    public async Task ResolveAsync_ResolutionOutlastsTheBudget_AsGiven()
    {
        var path = Path.Combine(_root, "memory", "card.md");
        using var release = new ManualResetEventSlim();
        using var budget = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var sent = await MemoryCardPaths.ResolveAsync(path, p =>
        {
            release.Wait(TimeSpan.FromSeconds(30));
            return "never";
        }, budget.Token);
        release.Set();

        Assert.Equal(path, sent);
    }

    [Fact]
    public async Task ResolveAsync_OnAFixedDrive_Resolved()
    {
        var path = Path.Combine(_root, "memory", "card.md");

        Assert.Equal("real", await MemoryCardPaths.ResolveAsync(path, _ => "real", Ct));
    }
}