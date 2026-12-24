using AgentsHub.Memory.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public sealed class FlipTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Flip_RefusedWhenDbDiffersFromFile()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        await h.SetTextInDbAsync(await h.FactIdAsync("Never boil it dry."), "Never let it boil dry.");
        var trip = await h.Directories.RoundTripAsync(h.Root, None);
        var only = Assert.Single(trip.Differences);
        Assert.Equal(("kettle.md", "text", 14),
            (Path.GetFileName(only.Path), only.Difference!.Reason, only.Difference.Line));
        var refused =
            await Assert.ThrowsAsync<RefusedException>(() =>
                h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None));
        Assert.Contains("kettle.md:14 text", refused.Message, StringComparison.Ordinal);
        Assert.Equal(DirectoryState.Shadow, (await h.Directories.ListAsync(None)).Single().State);
    }

    [Fact]
    public async Task Flip_RefusedWhenTheIndexDiffers_OrAFileIsNotInTheHub()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        await File.WriteAllTextAsync(h.PathOf("MEMORY.md"), BackFlowHost.Index + "- [Tea](tea.md)\n", Ct);
        await File.WriteAllTextAsync(h.PathOf("tea.md"), "The owner drinks green tea.\n", Ct);
        var trip = await h.Directories.RoundTripAsync(h.Root, None);
        Assert.Contains(trip.Differences,
            d => string.Equals(Path.GetFileName(d.Path), "MEMORY.md", StringComparison.Ordinal)
                 && string.Equals(d.Difference!.Reason, "text", StringComparison.Ordinal));
        Assert.Contains(trip.Differences, d => d.Path.Contains("tea.md", StringComparison.Ordinal));
        await Assert.ThrowsAsync<RefusedException>(() => h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None));
    }

    [Fact]
    public async Task Flip_RefusedWhenTheIndexBytesDiffer_LineEndingOrFinalNewline()
    {
        await using var h = await BackFlowHost.CreateAsync(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["kettle.md"] = BackFlowHost.Kettle,
            ["MEMORY.md"] = BackFlowHost.Index.Replace("\n", "\r\n", StringComparison.Ordinal)
        });
        await h.ImportAsync();
        Assert.True((await h.Directories.RoundTripAsync(h.Root, None)).IsClean);
        await File.WriteAllTextAsync(h.PathOf("MEMORY.md"), BackFlowHost.Index, Ct);
        var d = Assert.Single((await h.Directories.RoundTripAsync(h.Root, None)).Differences);
        Assert.Equal(("MEMORY.md", "line ending"), (Path.GetFileName(d.Path), d.Difference!.Reason));
    }

    [Fact]
    public async Task Flip_UnreadableFile_RefusedAsUnknown_NeverAsEqual()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        using (new FileStream(h.PathOf("kettle.md"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            if (!OperatingSystem.IsWindows())
                Assert.Skip("an exclusive lock that stops a read is a Windows behaviour");
            var trip = await h.Directories.RoundTripAsync(h.Root, None);
            Assert.False(trip.IsClean);
            Assert.Contains(trip.Unreadable, u => u.Contains("kettle.md", StringComparison.Ordinal));
            var refused =
                await Assert.ThrowsAsync<RefusedException>(() =>
                    h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None));
            Assert.Contains("could not be read", refused.Message, StringComparison.Ordinal);
        }

        Assert.Equal(DirectoryState.Shadow, (await h.Directories.ListAsync(None)).Single().State);
        Assert.Equal(3, (await h.FactsAsync("kettle.md")).Count);
    }

    [Fact]
    public async Task Flip_RefusedWhenTheHubCannotWriteACardFile()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var file = h.PathOf("kettle.md");
        File.SetAttributes(file, FileAttributes.ReadOnly);
        try
        {
            var refused =
                await Assert.ThrowsAsync<RefusedException>(() =>
                    h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None));
            Assert.Contains("cannot write", refused.Message, StringComparison.Ordinal);
            Assert.Contains("spec 4.8", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Assert.Equal(DirectoryState.Shadow, (await h.Directories.ListAsync(None)).Single().State);
        Assert.Empty(h.StrayFiles());
    }

    [Fact]
    public async Task Flip_CleanDirectory_Flips()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var trip = await h.Directories.RoundTripAsync(h.Root, None);
        Assert.Equal((2, 2, true), (trip.Files, trip.Equal, trip.IsClean));
        var view = await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        Assert.Equal((DirectoryState.Flipped, h.Db.Time.GetUtcNow(), 1), (view.State, view.FlippedAt, view.Cards));
        var row = Assert.Single(await h.ReadAsync(db => db.GeneratedFiles.ToListAsync(Ct)));
        Assert.Equal(BackFlowHost.Hash(h.PathOf("kettle.md")), row.ContentHash);
        Assert.Equal(BackFlowHost.Kettle, await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct));
        Assert.Empty(h.StrayFiles());
        await Assert.ThrowsAsync<RefusedException>(() => h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None));
        await h.UpdateAsync(await h.FactIdAsync("Never boil it dry."), "Never let it boil dry.");
        Assert.Equal(
            BackFlowHost.Kettle.Replace("Never boil it dry.", "Never let it boil dry.", StringComparison.Ordinal),
            await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct));
    }

    [Fact]
    public async Task OneFlipAtATime()
    {
        await using var h = await BackFlowHost.CreateAsync(secondRoot: true);
        await File.WriteAllTextAsync(Path.Combine(h.Other, "tea.md"), "The owner drinks green tea.\n", Ct);
        await h.ImportAsync();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Directories.AfterGate = async ct =>
        {
            gate.TrySetResult();
            await release.Task.WaitAsync(ct);
        };
        var first = h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        await gate.Task.WaitAsync(TestTimeouts.Hang, None);
        var second =
            await Assert.ThrowsAsync<RefusedException>(() =>
                h.Directories.FlipAsync(h.Other, ChangeContext.Owner, None));
        Assert.Contains("one directory at a time", second.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<RefusedException>(() => h.Directories.UnflipAsync(h.Root, ChangeContext.Owner, None));
        release.SetResult();
        await first;
        h.Directories.AfterGate = null;
        await h.Directories.FlipAsync(h.Other, ChangeContext.Owner, None);
        Assert.All(await h.Directories.ListAsync(None), d => Assert.Equal(DirectoryState.Flipped, d.State));
    }

    [Fact]
    public async Task Unflip_RestoresShadow()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        var bytes = await File.ReadAllBytesAsync(h.PathOf("kettle.md"), Ct);
        var view = await h.Directories.UnflipAsync(h.Root, ChangeContext.Owner, None);
        Assert.Equal((DirectoryState.Shadow, (DateTimeOffset?)null), (view.State, view.FlippedAt));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(h.PathOf("kettle.md"), Ct));
        await Assert.ThrowsAsync<RefusedException>(() => h.Directories.UnflipAsync(h.Root, ChangeContext.Owner, None));
        var dry = await h.FactIdAsync("Never boil it dry.");
        var fact = await h.Memory.GetFactAsync(new FactRef(dry), None);
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.Memory.UpdateFactAsync(new FactRef(dry), new FactPatch("Never let it boil dry."), fact.Revision,
                ChangeContext.Hub, None));
        var edited = BackFlowHost.Kettle.Replace("every month", "every second month", StringComparison.Ordinal);
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), edited, Ct);
        var r = await h.ChangedAsync("kettle.md");
        Assert.Equal((false, 1), (r.OwnWrite, r.Updated));
        Assert.Equal(edited, await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct));
        Assert.Equal(0, (await h.Directories.WriteAsync(h.Root, ChangeContext.Hub, None)).Written);
    }

    [Fact]
    public async Task UnknownDirectory_NotFound()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Directories.RoundTripAsync(Path.Combine(h.Tree, "none"), None));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            h.Directories.FlipAsync(Path.Combine(h.Tree, "none"), ChangeContext.Owner, None));
    }
}