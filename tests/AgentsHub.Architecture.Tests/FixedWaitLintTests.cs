namespace AgentsHub.Architecture.Tests;

/// <summary>
/// A correctness test waits for a signal, a poll or a cancellation within <c>TestTimeouts.Hang</c>, never a short literal a busy machine outruns.
/// A test of a deadline itself is listed in <see cref="DeadlineSites" /> with the reason.
/// </summary>
public sealed class FixedWaitLintTests
{
    private static readonly string Tests = Path.Combine(RepoRoot.Find(), "tests");

    /// <summary>
    ///     The deadline tests that keep a short limit: (file under tests/, text on the call's line). Each one tests a
    ///     cancellation or deadline itself, or is the tick of a bounded poll; the wait is the behaviour under test or the
    ///     pause between checks, not a guard against a hang.
    /// </summary>
    private static readonly (string File, string Line)[] DeadlineSites =
    [
        // a git call cancelled 200 ms in: the test is of the cancellation reaching the container's child git
        (@"AgentsHub.Graph.Tests\GitContainerTests.cs", "cancel.CancelAfter(TimeSpan.FromMilliseconds(200));"),
        // the caller's budget running out while the resolution hangs is the behaviour under test
        (@"AgentsHub.Cli.Tests\MemoryCardPathsTests.cs",
            "using var budget = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));"),
        // a caller that gives up while the worker still loads is the behaviour under test
        (@"AgentsHub.EndToEnd.Tests\WorkerTests.Query.cs",
            "using (var gaveUp = new CancellationTokenSource(TimeSpan.FromMilliseconds(300)))"),
        // one attempt of a retry loop bounded by the hang guard: the attempt's cut, not the bound
        (@"AgentsHub.Search.Tests\VectorIndexTests.cs",
            "using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(20));"),
        // the pause between two checks of a poll whose bound is the caller's token or within; the tick, not the bound
        (@"AgentsHub.TestSupport\Poll.cs", "await Task.Delay(Tick, ct).ConfigureAwait(false);"),
        (@"AgentsHub.EndToEnd.Tests\RestrictedProcess.cs", "await Task.Delay(Poll, ct);"),
        (@"QueueAppendProbe\Program.cs", "await Task.Delay(1);")
    ];

    /// <summary>This file and the scan's: their sample waits are text, not waits.</summary>
    private static readonly string[] Excluded = ["FixedWaitLintTests.cs", "FixedWaitScan.cs"];

    private static readonly HashSet<string> NoFields = new(StringComparer.Ordinal);

    [Fact]
    public void TestSources_FixedWaits_HeldToTheHangGuard()
    {
        var sources = Directory.EnumerateFiles(Tests, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !Excluded.Contains(Path.GetFileName(f), StringComparer.Ordinal))
            .Select(f => (File: Path.GetRelativePath(Tests, f), Text: File.ReadAllText(f)))
            .ToList();
        // a class's fields reach its partial files (SigninLinkTests.Streams.cs): fields are keyed by the name before the first dot
        var shortFields = sources.GroupBy(s => ClassOf(s.File), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (IReadOnlySet<string>)g.SelectMany(s => FixedWaitScan.ShortFields(s.Text))
                .ToHashSet(StringComparer.Ordinal), StringComparer.OrdinalIgnoreCase);

        var findings = sources
            .SelectMany(s => FixedWaitScan.Find(s.Text, shortFields[ClassOf(s.File)])
                .Where(f => !DeadlineSites.Any(d => string.Equals(d.File, s.File, StringComparison.OrdinalIgnoreCase)
                                                    && f.Text.Contains(d.Line, StringComparison.Ordinal)))
                .Select(f => $"{s.File}:{f.Line}: {f.Text}"))
            .ToList();

        Assert.True(findings.Count == 0,
            "a fixed wait under the 60 s hang guard: use TestTimeouts.Hang, or list a deadline test in DeadlineSites:\n"
            + string.Join('\n', findings));
    }

    [Fact]
    public void DeadlineSites_EachOne_StillInTheTree()
    {
        var stale = DeadlineSites.Where(d => !File.ReadAllText(Path.Combine(Tests, d.File)).Contains(d.Line, StringComparison.Ordinal));

        Assert.Empty(stale);
    }

    [Theory]
    [InlineData("await t.WaitAsync(TimeSpan.FromSeconds(5), ct);")]
    [InlineData("await t.WaitAsync(TimeSpan.FromMilliseconds(500));")]
    [InlineData("await Poll.UntilAsync(() => done, \"x (y)\",\n    TimeSpan.FromSeconds(30), ct);")]
    [InlineData("cts.CancelAfter(TimeSpan.FromSeconds(10));")]
    [InlineData("cts.CancelAfter(200);")]
    [InlineData("await Task.Delay(TimeSpan.FromSeconds(5), ct);")]
    [InlineData("await Task.WhenAny(held, Task.Delay(500, ct));")]
    [InlineData("using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));")]
    [InlineData("using var cts = new CancellationTokenSource(5_000);")]
    public void Find_PlantedShortLiteral_Found(string source)
    {
        Assert.Single(FixedWaitScan.Find(source, NoFields));
    }

    [Theory]
    [InlineData("await t.WaitAsync(Soon, Ct);")]
    [InlineData("await Poll.UntilAsync(() => done, \"x\", Soon, Ct);")]
    [InlineData("await Task.WhenAny(held, Task.Delay(Soon, Ct));")]
    [InlineData("using var exited = new CancellationTokenSource(Soon);")]
    public void Find_ShortField_Found(string call)
    {
        var source = "private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);\n"
                     + "async Task A() { " + call + " }";

        var fields = FixedWaitScan.ShortFields(source).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(2, Assert.Single(FixedWaitScan.Find(source, fields)).Line);
    }

    [Theory]
    [InlineData("await t.WaitAsync(TestTimeouts.Hang, ct);")]
    [InlineData("await t.WaitAsync(TimeSpan.FromSeconds(60), ct);")]
    [InlineData("await t.WaitAsync(TimeSpan.FromMinutes(2), ct);")]
    [InlineData("await Poll.UntilAsync(() => { time.Advance(TimeSpan.FromMilliseconds(100)); return done; }, \"x\", TestTimeouts.Hang, ct);")]
    [InlineData("await t.WaitAsync(config.IdleStop + TimeSpan.FromSeconds(15), ct);")]
    [InlineData("await Task.Delay(Timeout.Infinite, ct);")]
    [InlineData("await Task.Delay(TestTimeouts.Hang, ct);")]
    [InlineData("using var cts = new CancellationTokenSource();")]
    [InlineData("using var cts = new CancellationTokenSource(TestTimeouts.Hang);")]
    public void Find_HangGuardOrNestedLiteral_NotFound(string source)
    {
        Assert.Empty(FixedWaitScan.Find(source, NoFields));
    }

    /// <summary>A delay on a TimeProvider (a fake clock) is not a wall-clock wait.</summary>
    [Fact]
    public void Find_DelayOnATimeProvider_NotFound_TheSameDelayWithoutOne_Found()
    {
        Assert.Empty(FixedWaitScan.Find("var slow = Task.Delay(TimeSpan.FromMilliseconds(50), clock, ct);", NoFields));
        Assert.Single(FixedWaitScan.Find("var slow = Task.Delay(TimeSpan.FromMilliseconds(50), ct);", NoFields));
    }

    private static string ClassOf(string file)
    {
        var name = Path.GetFileName(file);
        return Path.Combine(Path.GetDirectoryName(file) ?? "", name[..name.IndexOf('.', StringComparison.Ordinal)]);
    }
}
