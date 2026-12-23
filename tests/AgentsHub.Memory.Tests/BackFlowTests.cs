using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Cards;
using AgentsHub.Memory.Domain;
using AgentsHub.Memory.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Time.Testing;

namespace AgentsHub.Memory.Tests;

public sealed partial class BackFlowTests
{
    private const string Descale = "Descale the kettle every month with citric acid.";
    private const string Fill = "Fill it to the line before boiling.";
    private const string Dry = "Never boil it dry.";
    private static readonly CancellationToken None = CancellationToken.None;

    private static readonly Dictionary<string, string> Contoso = new(StringComparer.Ordinal) { ["contoso"] = "Acme" };

    private static readonly string Raised = Edit(BackFlowHost.Kettle, "every month",
        "every month, Contoso filters only");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Edit(string text, string from, string to)
    {
        Assert.Contains(from, text, StringComparison.Ordinal);
        return text.Replace(from, to, StringComparison.Ordinal);
    }

    private static async Task<BackFlowHost> FlippedAsync()
    {
        var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        return h;
    }

    [Fact]
    public async Task Shadow_EditReRead_FileNeverWritten()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var before = await h.FactsAsync("kettle.md");
        var edited = Edit(Edit(BackFlowHost.Kettle, "every month", "every second month"),
                         "- Fill it to the line before boiling.\n", "")
                     + "\nKeep the lid closed while it boils.\n";
        var path = h.PathOf("kettle.md");
        await File.WriteAllTextAsync(path, edited, Ct);
        var written = File.GetLastWriteTimeUtc(path);

        var r = await h.ChangedAsync("kettle.md");

        Assert.Equal((false, 1, 1, 1, 1), (r.OwnWrite, r.Kept, r.Updated, r.Inserted, r.Retired));
        Assert.Empty(r.Conflicts);
        var after = await h.FactsAsync("kettle.md");
        Assert.Equal(
            ["Descale the kettle every second month with citric acid.", Dry, "Keep the lid closed while it boils."],
            after.Select(f => f.Text), StringComparer.Ordinal);
        Assert.Equal(before[2].Id, after[1].Id);
        Assert.Equal(before[0].Id,
            (await h.ReadAsync(db => db.Facts.SingleAsync(f => f.Id == after[0].Id, Ct))).SupersedesId);
        Assert.NotNull((await h.ReadAsync(db => db.Facts.SingleAsync(f => f.Id == before[1].Id, Ct))).ValidTo);
        Assert.Equal(edited, await File.ReadAllTextAsync(path, Ct));
        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
        Assert.Equal(edited, await h.RenderAsync("kettle.md"));
        Assert.Equal(0, await h.GeneratedRowsAsync());
        Assert.Empty(h.StrayFiles());
    }

    [Fact]
    public async Task Shadow_NeverWritten_EvenWhenTheHubDiffersAndAWriteIsAsked()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        await h.Directories.UnflipAsync(h.Root, ChangeContext.Owner, None);
        await h.SetTextInDbAsync(await h.FactIdAsync(Dry), "Never let it boil dry.");
        var card = await h.ReadAsync(db => db.Cards.SingleAsync(Ct));
        Assert.Equal(new WritePass(h.Root, false, 0, []),
            await h.Directories.WriteAsync(h.Root, ChangeContext.Hub, None));
        Assert.Empty(await h.Directories.WriteCardsAsync([card.RealPath], ChangeContext.Hub, None));
        Assert.Equal(new CardWrite(card.RealPath, false, null),
            await h.Generator.WriteCardAsync(card.Id, ChangeContext.Hub, None));
        await h.BackFlow.RescanAsync(ChangeContext.Hub, None);
        Assert.Equal(BackFlowHost.Kettle, await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct));
    }

    [Fact]
    public async Task Shadow_Unchanged_WritesNothing()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var rows = await h.LogCountAsync();
        var r = await h.ChangedAsync("kettle.md");
        Assert.Equal((false, 0, 0, 0, 0), (r.OwnWrite, r.Kept, r.Updated, r.Inserted, r.Retired));
        Assert.Equal(rows, await h.LogCountAsync());
    }

    [Fact]
    public async Task Flipped_OwnWrite_Ignored()
    {
        await using var h = await FlippedAsync();
        var rows = await h.LogCountAsync();
        Assert.True((await h.ChangedAsync("kettle.md")).OwnWrite);
        Assert.Equal(rows, await h.LogCountAsync());

        await h.UpdateAsync(await h.FactIdAsync(Dry), "Never let it boil dry.");
        Assert.Contains("- Never let it boil dry.\n", await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct),
            StringComparison.Ordinal);
        rows = await h.LogCountAsync();
        Assert.True((await h.ChangedAsync("kettle.md")).OwnWrite);
        Assert.Equal(0, (await h.Directories.WriteAsync(h.Root, ChangeContext.Hub, None)).Written);
        Assert.Equal(rows, await h.LogCountAsync());
        Assert.Empty(h.StrayFiles());
    }

    [Fact]
    public async Task Flipped_Edit_Applied_ThenRegenerated()
    {
        await using var h = await FlippedAsync();
        await h.UpdateAsync(await h.FactIdAsync(Dry), "Never let it boil dry.");
        var edited = Edit(await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct), "every month", "every second month");
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), edited, Ct);

        var r = await h.ChangedAsync("kettle.md");

        Assert.Equal((false, 2, 1, 0, 0), (r.OwnWrite, r.Kept, r.Updated, r.Inserted, r.Retired));
        Assert.Empty(r.Conflicts);
        Assert.Equal(edited, await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct));
        Assert.Equal(edited, await h.RenderAsync("kettle.md"));
        Assert.True((await h.ChangedAsync("kettle.md")).OwnWrite);
        await h.UpdateAsync(await h.FactIdAsync(Fill), "Fill it to the line, never above.");
        Assert.Equal(Edit(edited, Fill, "Fill it to the line, never above."), await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct));
        Assert.Empty(h.StrayFiles());
    }

    [Fact]
    public async Task Flipped_EditKeepsFreshness_TheSuccessorStaysStale()
    {
        await using var h = await FlippedAsync();
        var dry = await h.FactIdAsync(Dry);
        await h.Memory.MarkStaleAsync([dry], "the kettle was replaced", ChangeContext.Hub, None);
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), Edit(BackFlowHost.Kettle, Dry, "Never boil it empty."), Ct);
        await h.ChangedAsync("kettle.md");
        var successor = await h.ReadAsync(db => db.Facts.SingleAsync(f => f.SupersedesId == dry, Ct));
        Assert.True(successor.IsStale);
        Assert.Contains("the kettle was replaced", successor.StaleReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Conflict_FileWins_Listed_BothVersionsKept()
    {
        await using var h = await FlippedAsync();
        var file = h.PathOf("kettle.md");
        FactView hub;
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (!OperatingSystem.IsWindows())
                Assert.Skip("a read lock that stops a rename is a Windows behaviour");
            hub = await h.UpdateAsync(await h.FactIdAsync(Dry), "Never let it boil dry.");
        }

        Assert.Equal(BackFlowHost.Kettle, await File.ReadAllTextAsync(file, Ct));
        var edited = Edit(BackFlowHost.Kettle, "- Never boil it dry.", "- Never boil it dry again.");
        await File.WriteAllTextAsync(file, edited, Ct);

        var r = await h.ChangedAsync("kettle.md");

        var notice = Assert.Single(r.Conflicts);
        Assert.StartsWith(hub.DisplayId + ": " + FileConflict.FileEditApplied, notice, StringComparison.Ordinal);
        Assert.Equal([Descale, Fill, "Never boil it dry again."],
            (await h.FactsAsync("kettle.md")).Select(f => f.Text), StringComparer.Ordinal);
        var won = await h.FactIdAsync("Never boil it dry again.");
        var conflict = Assert.Single(await h.Directories.ConflictsAsync(h.Root, [h.Personal], None));
        Assert.Equal((hub.DisplayId, new FactRef(won).ToString(), "Never let it boil dry.", "Never boil it dry again."),
            (conflict.HubFact, conflict.FileFact, conflict.HubText, conflict.FileText));
        Assert.NotNull((await h.Memory.GetFactAsync(new FactRef(hub.Id), None)).ValidTo);
        Assert.Equal(edited, await File.ReadAllTextAsync(file, Ct));
        Assert.Equal(edited, await h.RenderAsync("kettle.md"));
        Assert.Empty(await h.Directories.ConflictsAsync(h.Root, [h.Work], None));
    }

    [Fact]
    public async Task Flipped_UnreadEdit_NeverOverwritten()
    {
        await using var h = await FlippedAsync();
        await h.SetTextInDbAsync(await h.FactIdAsync(Dry), "Never let it boil dry.");
        var edited = Edit(BackFlowHost.Kettle, "every month", "every second month");
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), edited, Ct);
        var pass = await h.Directories.WriteAsync(h.Root, ChangeContext.Hub, None);
        Assert.Equal(0, pass.Written);
        Assert.Contains("edited since the hub last read it", Assert.Single(pass.Skipped).Reason,
            StringComparison.Ordinal);
        Assert.Equal(edited, await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct));
    }

    [Fact]
    public async Task Flipped_UnreadableFile_NothingWritten_NothingRetired()
    {
        await using var h = await FlippedAsync();
        var ids = (await h.FactsAsync("kettle.md")).Select(f => f.Id).ToList();
        await h.SetTextInDbAsync(ids[2], "Never let it boil dry.");
        using (new FileStream(h.PathOf("kettle.md"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            if (!OperatingSystem.IsWindows())
                Assert.Skip("an exclusive lock that stops a read is a Windows behaviour");
            var pass = await h.Directories.WriteAsync(h.Root, ChangeContext.Hub, None);
            Assert.Contains("cannot be read", Assert.Single(pass.Skipped).Reason, StringComparison.Ordinal);
            await h.BackFlow.RescanAsync(ChangeContext.Hub, None);
        }

        Assert.Equal(ids, (await h.FactsAsync("kettle.md")).Select(f => f.Id));
        Assert.Equal(BackFlowHost.Kettle, await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct));
        Assert.Empty(h.StrayFiles());
    }

    [Fact]
    public async Task Flipped_MixedLineEndings_NeverNormalisedByAWrite()
    {
        await using var h = await FlippedAsync();
        var mixed = BackFlowHost.Kettle.Replace("\n", "\r\n", StringComparison.Ordinal)
            .Replace("# Kettle\r\n", "# Kettle\n", StringComparison.Ordinal);
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), mixed, Ct);
        await h.ChangedAsync("kettle.md");
        var fact = await h.Memory.GetFactAsync(new FactRef(await h.FactIdAsync(Dry)), None);
        await h.Memory.UpdateFactAsync(new FactRef(fact.Id), new FactPatch("Never let it boil dry."), fact.Revision,
            ChangeContext.Hub, None);
        var skipped = await h.Directories.WriteCardsAsync(fact.Cards, ChangeContext.Hub, None);
        Assert.Contains("never reproduced", Assert.Single(skipped).Reason, StringComparison.Ordinal);
        Assert.Equal(mixed, await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct));
    }

    [Fact]
    public async Task WatcherBurst_OneBackFlow()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        var time = new FakeTimeProvider();
        using var events = new FakeEvents();
        var batches = new List<IReadOnlyList<string>>();
        var results = new List<BackFlowResult>();
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rescanned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new MemoryWatcher([h.Root], async (paths, ct) =>
        {
            lock (batches)
            {
                batches.Add(paths);
            }

            foreach (var p in paths)
                results.Add(await h.BackFlow.FileChangedAsync(p, ChangeContext.Hub, ct));
            first.TrySetResult();
        }, _ =>
        {
            rescanned.TrySetResult();
            return Task.CompletedTask;
        }, time, events: d => events);
        await using (watcher)
        {
            watcher.Start();
            await rescanned.Task.WaitAsync(TestTimeouts.Hang, Ct);
            await File.WriteAllTextAsync(h.PathOf("kettle.md"), Edit(BackFlowHost.Kettle, "every month", "every second month"), Ct);
            for (var i = 0; i < 40; i++)
                events.Raise(h.PathOf("kettle.md"));
            events.Raise(h.PathOf("notes.txt"));
            await WatcherTests.DriveAsync(time, first.Task);
        }

        Assert.Equal([h.PathOf("kettle.md")], Assert.Single(batches));
        Assert.Equal(1, Assert.Single(results).Updated);
        Assert.Equal("Descale the kettle every second month with citric acid.",
            (await h.FactsAsync("kettle.md"))[0].Text);
    }

    [Fact]
    public async Task Flipped_NewCardFile_Imported_ThenItsOwn()
    {
        await using var h = await FlippedAsync();
        var tea = "---\nname: tea\ndescription: Tea\nmetadata:\n  type: user\n---\n\nThe owner drinks green tea.\n";
        await File.WriteAllTextAsync(h.PathOf("tea.md"), tea, Ct);
        var r = await h.ChangedAsync("tea.md");
        Assert.Equal((false, 1), (r.OwnWrite, r.Inserted));
        Assert.Equal(["The owner drinks green tea."], (await h.FactsAsync("tea.md")).Select(f => f.Text), StringComparer.Ordinal);
        Assert.Equal(tea, await File.ReadAllTextAsync(h.PathOf("tea.md"), Ct));
        Assert.True((await h.ChangedAsync("tea.md")).OwnWrite);
        Assert.Equal(BackFlowHost.Index, await File.ReadAllTextAsync(h.PathOf("MEMORY.md"), Ct));
    }

    [Fact]
    public async Task Flipped_DeletedCardFile_FactsRetired_NeverWrittenBack()
    {
        await using var h = await FlippedAsync();
        var ids = (await h.FactsAsync("kettle.md")).Select(f => f.Id).ToList();
        File.Delete(h.PathOf("kettle.md"));
        var r = await h.ChangedAsync("kettle.md");
        Assert.Equal((false, 3), (r.OwnWrite, r.Retired));
        await h.Directories.WriteAsync(h.Root, ChangeContext.Hub, None);
        Assert.False(File.Exists(h.PathOf("kettle.md")));
        Assert.All(await h.ReadAsync(db => db.Facts.Where(f => ids.Contains(f.Id)).ToListAsync(Ct)),
            f => Assert.NotNull(f.ValidTo));
    }

    [Fact]
    public async Task Flipped_DeletedCardFile_StillShownElsewhere_KeepsItsFacts()
    {
        await using var h = await BackFlowHost.CreateAsync(secondRoot: true);
        if (!BackFlowHost.TryLink(Path.Combine(h.Other, "kettle.md"), h.PathOf("kettle.md")))
            Assert.Skip("symbolic links cannot be created here");
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        await h.Directories.FlipAsync(h.Other, ChangeContext.Owner, None);
        var ids = (await h.FactsAsync("kettle.md")).Select(f => f.Id).ToList();
        File.Delete(Path.Combine(h.Other, "kettle.md"));
        await h.BackFlow.FileChangedAsync(Path.Combine(h.Other, "kettle.md"), ChangeContext.Hub, None);
        Assert.Equal(ids, (await h.FactsAsync("kettle.md")).Select(f => f.Id));
        Assert.Equal(BackFlowHost.Kettle, await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct));
    }

    [Fact]
    public async Task Flipped_IndexEdit_Applied_NeverWritten()
    {
        await using var h = await FlippedAsync();
        var index = BackFlowHost.Index + "- [Tea](tea.md) — what the owner drinks\n";
        await File.WriteAllTextAsync(h.PathOf("MEMORY.md"), index, Ct);
        var r = await h.ChangedAsync("MEMORY.md");
        Assert.False(r.OwnWrite);
        var lines = await h.ReadAsync(db =>
            db.IndexLines.Where(l => !l.IsRemoved).OrderBy(l => l.Ordinal).Select(l => l.Raw).ToListAsync(Ct));
        Assert.Equal(index.TrimEnd('\n').Split('\n'), lines, StringComparer.Ordinal);
        Assert.Equal(index, await File.ReadAllTextAsync(h.PathOf("MEMORY.md"), Ct));
        Assert.True((await h.Directories.RoundTripAsync(h.Root, None)).Differences.All(d =>
            !d.Path.EndsWith("MEMORY.md", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Rescan_TakesInEditsWithoutEvents_AndWritesPendingHubChanges()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        await File.WriteAllTextAsync(h.PathOf("kettle.md"), Edit(BackFlowHost.Kettle, "every month", "every second month"), Ct);
        Assert.Equal(1, Assert.Single(await h.BackFlow.RescanAsync(ChangeContext.Hub, None)).Updated);
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        await h.SetTextInDbAsync(await h.FactIdAsync(Dry), "Never let it boil dry.");
        await h.BackFlow.RescanAsync(ChangeContext.Hub, None);
        Assert.Equal(await h.RenderAsync("kettle.md"), await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct));
        Assert.Contains("Never let it boil dry.", await File.ReadAllTextAsync(h.PathOf("kettle.md"), Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OutsideTheRoots_OrNotMarkdown_Refused()
    {
        await using var h = await BackFlowHost.CreateAsync();
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.BackFlow.FileChangedAsync(Path.Combine(h.Tree, "elsewhere.md"), ChangeContext.Hub, None));
        await Assert.ThrowsAsync<RefusedException>(() =>
            h.BackFlow.FileChangedAsync(h.PathOf("notes.txt"), ChangeContext.Hub, None));
    }

    [Fact]
    public async Task Migration_BackFlow_UpgradesAnExistingDirectory()
    {
        var file = Path.Combine(Path.GetTempPath(), "aghub-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        try
        {
            var options = new DbContextOptionsBuilder<MemoryDbContext>().UseSqlite($"Data Source={file};Pooling=False")
                .Options;
            await using (var db = new MemoryDbContext(options))
            {
                var migrator = AccessorExtensions.GetService<IMigrator>(db);
                await migrator.MigrateAsync("20261007063719_EmbeddingVersionIndexes", Ct);
                await db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO mem_Directory (OrgId, Path, RealPath, HasIndex, State, Revision) VALUES (1, '/m', '/m', 1, 'Shadow', 1)",
                    Ct);
                await migrator.MigrateAsync(null, Ct);
            }

            await using (var db = new MemoryDbContext(options))
            {
                var dir = await db.Directories.SingleAsync(Ct);
                Assert.Equal((LineEnding.Lf, false, false, DirectoryState.Shadow),
                    (dir.IndexLineEnding, dir.IndexHasBom, dir.IndexEndsWithNewline, dir.State));
                Assert.Equal(0, await db.Conflicts.CountAsync(Ct));
                await Assert.ThrowsAsync<SqliteException>(() =>
                    db.Database.ExecuteSqlRawAsync("UPDATE mem_Directory SET IndexLineEnding = 'Cr'", Ct));
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(file);
        }
    }

    private sealed class FakeEvents : IFileEvents
    {
        private Action<string>? _changed;

        public void Start(Action<string> changed, Action<Exception> lost)
        {
            _changed = changed;
        }

        public void Dispose()
        {
        }

        public void Raise(string path)
        {
            _changed!(path);
        }
    }
}