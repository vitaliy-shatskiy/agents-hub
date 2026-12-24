using AgentsHub.Graph;
using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Import;
using AgentsHub.Paths;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public sealed class SwitchSupportTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<BackFlowHost> HostAsync(bool secondRoot = false)
    {
        var h = await BackFlowHost.CreateAsync(secondRoot: secondRoot);
        if (secondRoot)
            await File.WriteAllTextAsync(Path.Combine(h.Other, "tea.md"), "The owner drinks green tea.\n", Ct);
        await h.ImportAsync();
        return h;
    }

    private static async Task<string> DirectoryPathAsync(BackFlowHost h, string root)
    {
        return (await h.Directories.ListAsync(None)).Single(d => string.Equals(d.Path,
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), StringComparison.OrdinalIgnoreCase)).Path;
    }

    private static string[] Listing(BackFlowHost h)
    {
        return
        [
            .. Directory
                .GetFileSystemEntries(h.Tree, "*",
                    new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.None })
                .Order(StringComparer.Ordinal)
        ];
    }

    private static void SetReadOnly(BackFlowHost h, bool readOnly)
    {
        foreach (var file in Directory.GetFiles(h.Root, "*",
                     new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.None }))
            File.SetAttributes(file, readOnly ? FileAttributes.ReadOnly : FileAttributes.Normal);
    }

    [Fact]
    public async Task Readiness_Clean_Ready_NothingChanged()
    {
        await using var h = await HostAsync();
        var log = await h.LogCountAsync();
        var r = await h.Directories.FlipReadinessAsync(h.Root, None);
        Assert.True(r.Ready, string.Join("; ", r.Reasons));
        Assert.Empty(r.Reasons);
        Assert.Equal(["kettle.md"], r.CardFiles);
        Assert.Equal(1, r.CardFileCount);
        Assert.Equal(DirectoryState.Shadow, (await h.Directories.ListAsync(None)).Single().State);
        Assert.Equal(0, await h.GeneratedRowsAsync());
        Assert.Equal(log, await h.LogCountAsync());
        Assert.Empty(h.StrayFiles());
    }

    [Fact]
    public async Task Readiness_Differs_NamesFile()
    {
        await using var h = await HostAsync();
        await File.WriteAllTextAsync(h.PathOf("kettle.md"),
            BackFlowHost.Kettle.Replace("Never boil it dry.", "Never let it boil dry.", StringComparison.Ordinal), Ct);
        var r = await h.Directories.FlipReadinessAsync(h.Root, None);
        Assert.False(r.Ready);
        Assert.Contains(r.Reasons, x => x.Contains("kettle.md:14 text", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Readiness_ReadOnlyCard_NamesMissingGrant()
    {
        await using var h = await HostAsync();
        var card = RealPaths.Resolve(h.PathOf("kettle.md"));
        File.SetAttributes(h.PathOf("kettle.md"), FileAttributes.ReadOnly);
        try
        {
            var r = await h.Directories.FlipReadinessAsync(h.Root, None);
            Assert.False(r.Ready);
            Assert.Contains(r.Reasons, x => x.StartsWith($"the hub cannot write {card} (", StringComparison.Ordinal)
                                            && x.EndsWith(
                                                "); grant the hub's account Modify on its directory (spec 4.8)",
                                                StringComparison.Ordinal));
        }
        finally
        {
            File.SetAttributes(h.PathOf("kettle.md"), FileAttributes.Normal);
        }

        Assert.Empty(h.StrayFiles());
        Assert.Equal(DirectoryState.Shadow, (await h.Directories.ListAsync(None)).Single().State);
    }

    [Theory]
    [InlineData("database differs")]
    [InlineData("read-only card")]
    [InlineData("no rescan")]
    [InlineData("already flipped")]
    public async Task Readiness_SameReasonsAsFlipRefusal(string setup)
    {
        await using var h = await HostAsync();
        switch (setup)
        {
            case "database differs":
                await h.SetTextInDbAsync(await h.FactIdAsync("Never boil it dry."), "Never let it boil dry.");
                break;
            case "read-only card":
                File.SetAttributes(h.PathOf("kettle.md"), FileAttributes.ReadOnly);
                break;
            case "no rescan":
                h.RescanMissing = "no enabled job of kind memory-rescan is registered";
                break;
            default:
                await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
                break;
        }

        try
        {
            var r = await h.Directories.FlipReadinessAsync(h.Root, None);
            Assert.False(r.Ready);
            Assert.NotEmpty(r.Reasons);
            var refused =
                await Assert.ThrowsAsync<RefusedException>(() =>
                    h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None));
            Assert.All(r.Reasons, reason => Assert.Contains(reason, refused.Message, StringComparison.Ordinal));
        }
        finally
        {
            File.SetAttributes(h.PathOf("kettle.md"), FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task Flip_ReportsFourStepsInOrder_InsideTheTurn()
    {
        await using var h = await HostAsync(true);
        var root = await DirectoryPathAsync(h, h.Root);
        var steps = new List<FlipStep>();
        var started = new List<Task>();
        string? running = null;
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None, step =>
        {
            steps.Add(step);
            if (step != FlipStep.Write)
                return;
            running = h.Directories.InProgress;
            started.Add(h.Directories.FlipAsync(h.Other, ChangeContext.Owner, None));
            started.Add(h.Directories.UnflipAsync(h.Root, ChangeContext.Owner, None));
        });
        Assert.Equal([FlipStep.Compare, FlipStep.Hold, FlipStep.MarkOwned, FlipStep.Write], steps);
        Assert.Equal(root, running);
        Assert.Equal(2, started.Count);
        foreach (var task in started)
            Assert.Contains("one directory at a time", (await Assert.ThrowsAsync<RefusedException>(() =>
                    // the flip and unflip started inside the callback end by their own refusal; the hang guard bounds a missing one
                    task.WaitAsync(TestTimeouts.Hang, CancellationToken.None))).Message,
                StringComparison.Ordinal);
        Assert.Equal(DirectoryState.Shadow, (await h.Directories.ListAsync(None)).Single(d => !string.Equals(d.Path, root, StringComparison.Ordinal)).State);
    }

    [Fact]
    public async Task Flip_CancelledAfterHold_StaysShadow_NextFlipSucceeds()
    {
        await using var h = await HostAsync();
        using var cts = new CancellationTokenSource();
        h.Directories.AfterHold = async ct =>
        {
            await cts.CancelAsync();
            ct.ThrowIfCancellationRequested();
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            h.Directories.FlipAsync(h.Root, ChangeContext.Owner, cts.Token));
        Assert.Equal(DirectoryState.Shadow, (await h.Directories.ListAsync(None)).Single().State);
        Assert.Equal(1, await h.GeneratedRowsAsync());
        Assert.Null(h.Directories.InProgress);
        h.Directories.AfterHold = null;
        var view = await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        Assert.Equal(DirectoryState.Flipped, view.State);
        Assert.Equal(1, await h.GeneratedRowsAsync());
        Assert.Equal(BackFlowHost.Kettle, await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct));
    }

    [Fact]
    public async Task UnflipReadiness_Flipped_Ready_NoProbe()
    {
        await using var h = await HostAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        SetReadOnly(h, true);
        try
        {
            var before = Listing(h);
            var r = await h.Directories.UnflipReadinessAsync(h.Root, None);
            Assert.True(r.Ready, string.Join("; ", r.Reasons));
            Assert.Equal(["kettle.md"], r.CardFiles);
            Assert.Equal(1, r.CardFileCount);
            Assert.Equal(before, Listing(h));
        }
        finally
        {
            SetReadOnly(h, false);
        }

        await h.Directories.UnflipAsync(h.Root, ChangeContext.Owner, None);
        var shadow = await h.Directories.UnflipReadinessAsync(h.Root, None);
        Assert.False(shadow.Ready);
        Assert.Contains(shadow.Reasons, x => x.EndsWith("is not flipped", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FileChanged_Force_ReadsEvenWhenHashMatches()
    {
        await using var h = await HostAsync();
        var real = RealPaths.Resolve(h.PathOf("kettle.md"));
        Assert.Equal(BackFlowHost.Hash(h.PathOf("kettle.md")),
            await h.ReadAsync(db => db.Cards.Where(c => c.RealPath == real).Select(c => c.ContentHash).SingleAsync(Ct)));
        var counting = new CountingImporter(h.Importer);
        using var flow = new BackFlowService(h.Db.Reader, counting, h.Generator, h.Options.Roots, TimeProvider.System);
        await flow.FileChangedAsync(h.PathOf("kettle.md"), ChangeContext.Hub, None);
        Assert.Equal(0, counting.Imports);
        var result = await flow.FileChangedAsync(h.PathOf("kettle.md"), ChangeContext.Hub, None, true);
        Assert.Equal(1, counting.Imports);
        Assert.Equal(3, (await h.FactsAsync("kettle.md")).Count);
        Assert.Equal(0, result.Updated + result.Inserted + result.Retired);
    }

    [Fact]
    public async Task InProgress_SetDuringFlip_ClearedAfter()
    {
        await using var h = await HostAsync(true);
        var root = await DirectoryPathAsync(h, h.Root);
        Assert.Null(h.Directories.InProgress);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Directories.AfterGate = async ct =>
        {
            gate.TrySetResult();
            await release.Task.WaitAsync(ct);
        };
        var first = h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        await gate.Task.WaitAsync(TestTimeouts.Hang, None);
        Assert.Equal(root, h.Directories.InProgress);
        await Assert.ThrowsAsync<RefusedException>(() => h.Directories.FlipAsync(h.Other, ChangeContext.Owner, None));
        Assert.Equal(root, h.Directories.InProgress);
        release.SetResult();
        await first;
        Assert.Null(h.Directories.InProgress);
    }

    [Fact]
    public async Task Readiness_DuringFlip_SaysOneAtATime()
    {
        await using var h = await HostAsync(true);
        var root = await DirectoryPathAsync(h, h.Root);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Directories.AfterGate = async ct =>
        {
            gate.TrySetResult();
            await release.Task.WaitAsync(ct);
        };
        var first = h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        await gate.Task.WaitAsync(TestTimeouts.Hang, None);
        try
        {
            var flip = await h.Directories.FlipReadinessAsync(h.Other, None);
            var unflip = await h.Directories.UnflipReadinessAsync(h.Other, None);
            foreach (var r in new[] { flip, unflip })
            {
                Assert.False(r.Ready);
                Assert.Contains($"another flip or unflip is in progress: {root}", r.Reasons, StringComparer.Ordinal);
            }
        }
        finally
        {
            release.SetResult();
            await first;
        }

        Assert.True((await h.Directories.FlipReadinessAsync(h.Other, None)).Ready);
    }

    [Fact]
    public async Task Readiness_MissingCardFile_OwnReason_NoPermissionReason()
    {
        await using var h = await HostAsync();
        var card = RealPaths.Resolve(h.PathOf("kettle.md"));
        File.Delete(h.PathOf("kettle.md"));
        var r = await h.Directories.FlipReadinessAsync(h.Root, None);
        Assert.False(r.Ready);
        Assert.Contains($"{card}: the file is missing - rescan or import first", r.Reasons, StringComparer.Ordinal);
        Assert.DoesNotContain(r.Reasons, x => x.Contains("cannot write", StringComparison.Ordinal));
        var refused =
            await Assert.ThrowsAsync<RefusedException>(() =>
                h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None));
        Assert.Contains($"{card}: the file is missing - rescan or import first", refused.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain("cannot write", refused.Message, StringComparison.Ordinal);
        Assert.Empty(h.StrayFiles());
    }

    [Fact]
    public async Task Readiness_MissingCardFile_ListedOnce()
    {
        await using var h = await HostAsync();
        var card = RealPaths.Resolve(h.PathOf("kettle.md"));
        File.Delete(h.PathOf("kettle.md"));
        var r = await h.Directories.FlipReadinessAsync(h.Root, None);
        var refused =
            await Assert.ThrowsAsync<RefusedException>(() =>
                h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None));
        Assert.Equal($"{card}: the file is missing - rescan or import first",
            Assert.Single(r.Reasons, x => x.Contains(card, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(refused.Message.IndexOf(card, StringComparison.OrdinalIgnoreCase),
            refused.Message.LastIndexOf(card, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Flip_WritePassStopped_StillFlipped_SaysNotWritten()
    {
        await using var h = await HostAsync();
        using var cts = new CancellationTokenSource();
        var view = await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, cts.Token, step =>
        {
            if (step == FlipStep.Write)
                cts.Cancel();
        });
        Assert.Equal(DirectoryState.Flipped, view.State);
        var left = Assert.Single(view.NotWritten);
        Assert.Contains("the write pass stopped", left.Reason, StringComparison.Ordinal);
        Assert.Equal(DirectoryState.Flipped, (await h.Directories.ListAsync(None)).Single().State);
        Assert.Null(h.Directories.InProgress);
        await h.Directories.UnflipAsync(h.Root, ChangeContext.Owner, None);
        Assert.Empty((await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None)).NotWritten);
    }

    [Fact]
    public async Task Import_LineTotals_CoverageFailure()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["kettle.md"] = BackFlowHost.Kettle, ["MEMORY.md"] = BackFlowHost.Index,
            ["notes.md"] = "First line.\n\nSecond line.\n"
        };
        await using var h = await BackFlowHost.CreateAsync(files);
        var importer = new MemoryImporter(h.Db.Writer, h.Db.Reader, h.Ubt,
            new GraphService(h.Db.Writer, h.Db.Reader, h.Ubt), WorkTermMatcher.None, [], new LosingCutter());
        var report = await importer.ImportAsync(h.Options, ChangeContext.Owner, None);
        var failure = Assert.Single(report.CoverageFailures);
        Assert.EndsWith("notes.md", failure.RealPath, StringComparison.Ordinal);
        Assert.NotEmpty(failure.LostLines);
        Assert.Equal(14 + 3, report.SourceLines);
        Assert.Equal(report.SourceLines - failure.LostLines.Count, report.LinesLanded);
    }

    [Fact]
    public async Task Import_LineTotals()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["kettle.md"] = BackFlowHost.Kettle,
            ["MEMORY.md"] = BackFlowHost.Index,
            ["tea.md"] = "The owner drinks green tea.\n",
            ["notes.md"] = "First line.\nSecond line."
        };
        await using var h = await BackFlowHost.CreateAsync(files);
        var report = await h.ImportAsync();

        static int Lines(string text)
        {
            return text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
        }

        var expected = Lines(BackFlowHost.Kettle) + 1 + 2;
        Assert.Equal(17, expected);
        Assert.Empty(report.CoverageFailures);
        Assert.Equal((expected, expected), (report.SourceLines, report.LinesLanded));
        Assert.Equal(expected, (await h.ImportAsync()).SourceLines);
    }

    private sealed class CountingImporter(IMemoryImporter inner) : IMemoryImporter
    {
        public int Imports { get; private set; }

        public Task<MemoryImportReport> ImportAsync(MemoryImportOptions request, ChangeContext ctx,
            CancellationToken ct)
        {
            Imports++;
            return inner.ImportAsync(request, ctx, ct);
        }

        public Task<MemoryImportReport> VerifyAsync(MemoryImportOptions request, CancellationToken ct)
        {
            return inner.VerifyAsync(request, ct);
        }
    }

    private sealed class LosingCutter : IFactCutter
    {
        public CutCard Cut(CardDocument document)
        {
            var good = new FactCutter().Cut(document);
            return document.Lines.Any(l => l.Contains("Second line", StringComparison.Ordinal))
                ? good with { Segments = [.. good.Segments.Take(good.Segments.Count - 1)] }
                : good;
        }
    }
}