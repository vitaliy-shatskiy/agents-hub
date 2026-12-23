using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using AgentsHub.Paths;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public abstract partial class ImportTests
{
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

    private string Elsewhere()
    {
        var elsewhere = Directory.CreateDirectory(Path.Combine(_tree, "elsewhere")).FullName;
        File.WriteAllText(Path.Combine(elsewhere, "far.md"), CardText("far", "A card in a linked directory."));
        return elsewhere;
    }

    private Task<List<string>> ShownAsAsync(string realPath)
    {
        return ReadAsync(db => (from c in db.Cards
                                where c.RealPath == realPath
                                join v in db.CardVisibilities on c.Id equals v.CardId
                                where !v.IsRemoved
                                orderby v.FileName
                                select v.FileName).ToListAsync());
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification =
            "xUnit runs public test classes only; a nested class per file is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Links : ImportTests
    {
        [Fact]
        public async Task Junction_BackToAnAncestor_ImportEnds_EveryCardOnce()
        {
            await StartAsync();
            Junction(Path.Combine(Personal, "loop"), Personal);
            Junction(Path.Combine(Personal, "notes", "up"), Personal);
            Junction(Path.Combine(Personal, "notes", "self"), Path.Combine(Personal, "notes"));
            Assert.NotNull(new DirectoryInfo(Path.Combine(Personal, "loop")).LinkTarget);
            var r = await ImportAsync();
            Assert.Equal((8, 0), (r.Cards, r.SeenThroughJunctions));
            Assert.Empty(r.Unreadable);
            Assert.Equal(8, await ReadAsync(db => db.Cards.CountAsync()));
            Assert.Equal(["kettle.md"], await ShownAsAsync(RealPaths.Resolve(Path.Combine(Personal, "kettle.md"))));
            Assert.Equal(["notes/dup.md"],
                await ShownAsAsync(RealPaths.Resolve(Path.Combine(Personal, "notes", "dup.md"))));
            var rows = await LogCountAsync();
            await ImportAsync();
            Assert.Equal(rows, await LogCountAsync());
        }

        [Fact]
        public async Task Junctions_TwoToOneDirectory_CardOnce_UnderTheFirstName()
        {
            await StartAsync();
            var elsewhere = Elsewhere();
            Junction(Path.Combine(Personal, "b-link"), elsewhere);
            Junction(Path.Combine(Personal, "a-link"), elsewhere);
            var r = await ImportAsync();
            Assert.Equal((9, 0), (r.Cards, r.SeenThroughJunctions));
            Assert.Empty(r.Unreadable);
            var far = RealPaths.Resolve(Path.Combine(elsewhere, "far.md"));
            Assert.Equal(far, RealPaths.Resolve(Path.Combine(Personal, "b-link", "far.md")));
            Assert.Equal(1, await ReadAsync(db => db.Cards.CountAsync(c => c.Slug == "far")));
            Assert.Equal(["a-link/far.md"], await ShownAsAsync(far));
        }

        [Fact]
        public async Task Junction_OneDirectoryInTwoRoots_OneCard_ShownByBoth_StricterOrganisation()
        {
            await StartAsync();
            var elsewhere = Elsewhere();
            Junction(Path.Combine(Personal, "org"), elsewhere);
            Junction(Path.Combine(Work, "org"), elsewhere);
            var r = await ImportAsync();
            Assert.Equal((9, 1), (r.Cards, r.SeenThroughJunctions));
            Assert.Empty(r.Unreadable);
            var far = RealPaths.Resolve(Path.Combine(elsewhere, "far.md"));
            var card = await ReadAsync(db => db.Cards.SingleAsync(c => c.RealPath == far));
            Assert.Equal(_work, card.OrgId);
            Assert.Equal(["org/far.md", "org/far.md"], await ShownAsAsync(far));
            var rows = await LogCountAsync();
            await ImportAsync();
            Assert.Equal(rows, await LogCountAsync());
        }

        [Fact]
        public async Task Junctions_PointingAtEachOther_Reported_ImportEnds()
        {
            await StartAsync();
            var ping = Path.Combine(Personal, "ping");
            var pong = Path.Combine(Personal, "pong");
            Directory.CreateDirectory(pong);
            Junction(ping, pong);
            Directory.Delete(pong);
            Junction(pong, ping);
            var r = await ImportAsync();
            Assert.Equal(8, r.Cards);
            Assert.Equal([ping, pong], r.Unreadable.Select(u => u.Path).Order(StringComparer.Ordinal));
        }

        [Fact]
        public async Task Junction_TargetGone_Reported_ImportEnds()
        {
            await StartAsync();
            var elsewhere = Elsewhere();
            var gone = Path.Combine(Personal, "gone");
            Junction(gone, elsewhere);
            TempDirs.DeleteTree(elsewhere);
            var r = await ImportAsync();
            Assert.Equal(8, r.Cards);
            Assert.Equal([gone], r.Unreadable.Select(u => u.Path));
        }

        [Fact]
        public void DeleteTree_LinkBackAndLinkOut_Ends_TargetUntouched()
        {
            var tree = Directory.CreateTempSubdirectory("aghub-links-").FullName;
            var outside = Directory.CreateTempSubdirectory("aghub-target-").FullName;
            var kept = Path.Combine(outside, "kept.txt");
            try
            {
                var inner = Directory.CreateDirectory(Path.Combine(tree, "a", "b")).FullName;
                var own = Path.Combine(inner, "own.txt");
                File.WriteAllText(own, "x");
                File.SetAttributes(own, FileAttributes.ReadOnly);
                File.WriteAllText(kept, "x");
                File.SetAttributes(kept, FileAttributes.ReadOnly);
                Junction(Path.Combine(inner, "loop"), tree);
                Junction(Path.Combine(tree, "out"), outside);
                Assert.Equal(["a", "b", "own.txt"],
                    TempDirs.Entries(tree).Select(e => e.Name).Order(StringComparer.Ordinal));
                TempDirs.DeleteTree(tree);
                Assert.False(Directory.Exists(tree));
                Assert.True(File.GetAttributes(kept).HasFlag(FileAttributes.ReadOnly));
            }
            finally
            {
                if (File.Exists(kept))
                    File.SetAttributes(kept, FileAttributes.Normal);
                TempDirs.DeleteTree(tree);
                TempDirs.DeleteTree(outside);
            }
        }
    }
}