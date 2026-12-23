using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using AgentsHub.Memory.BackFlow;
using AgentsHub.Memory.Domain;
using Microsoft.EntityFrameworkCore;

namespace AgentsHub.Memory.Tests;

public sealed class BackFlowWriteTests
{
    private const string Dry = "Never boil it dry.";
    private static readonly CancellationToken None = CancellationToken.None;

    private static async Task<BackFlowHost> FlippedAsync()
    {
        var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        await h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None);
        return h;
    }

    private static async Task<IReadOnlyList<SkippedWrite>> HubChangeAsync(BackFlowHost h)
    {
        var fact = await h.Memory.GetFactAsync(new FactRef(await h.FactIdAsync(Dry)), None);
        var next = await h.Memory.UpdateFactAsync(new FactRef(fact.Id), new FactPatch("Never let it boil dry."),
            fact.Revision, ChangeContext.Hub, None);
        return await h.Directories.WriteCardsAsync(next.Cards, ChangeContext.Hub, None);
    }

    [Fact]
    public async Task ASessionWritesBetweenTheLastLookAndTheReplace_ItsContentIsPutBack_AndTakenIn()
    {
        await using var h = await FlippedAsync();
        var session = BackFlowHost.Kettle.Replace("every month", "every second month", StringComparison.Ordinal);
        var raced = 0;
        h.Generator.BeforeReplace = path =>
        {
            if (raced++ == 0)
                File.WriteAllText(path, session);
        };
        var hashBefore = (await h.ReadAsync(db => db.Cards.SingleAsync())).ContentHash;

        var skipped = await HubChangeAsync(h);

        Assert.Contains("put back", Assert.Single(skipped).Reason, StringComparison.Ordinal);
        Assert.Equal(session, File.ReadAllText(h.PathOf("kettle.md")));
        Assert.Equal(hashBefore,
            (await h.ReadAsync(db => db.Cards.SingleAsync())).ContentHash);
        Assert.Empty(h.StrayFiles());
        h.Generator.BeforeReplace = null;
        var r = await h.ChangedAsync("kettle.md");
        Assert.False(r.OwnWrite);
        Assert.Equal(2, r.Updated);
        Assert.Single(r.Conflicts);
        Assert.Equal("Descale the kettle every second month with citric acid.",
            (await h.FactsAsync("kettle.md"))[0].Text);
    }

    [Fact]
    public async Task TwoSessionsRace_TheNewestContentEndsInTheFile_NothingLeftBehind()
    {
        await using var h = await FlippedAsync();
        var first = BackFlowHost.Kettle.Replace("every month", "every second month", StringComparison.Ordinal);
        var second = BackFlowHost.Kettle.Replace("every month", "every third month", StringComparison.Ordinal);
        var call = 0;
        h.Generator.BeforeReplace = path =>
        {
            // the first session writes before the hub's replace, the second before the hub puts the first one's content back
            switch (call++)
            {
                case 0:
                    File.WriteAllText(path, first);
                    break;
                case 1:
                    File.WriteAllText(path, second);
                    break;
            }
        };
        var skipped = await HubChangeAsync(h);
        Assert.Contains("put back", Assert.Single(skipped).Reason, StringComparison.Ordinal);
        Assert.Equal(second, File.ReadAllText(h.PathOf("kettle.md")));
        Assert.Empty(h.StrayFiles());
    }

    [Fact]
    public async Task SessionsRaceEveryPutBack_TheDisplacedContentIsKept_AndListedAsAConflict()
    {
        await using var h = await FlippedAsync();
        var call = 0;
        // a new session's content lands before the hub's replace and before every put-back: the write gives up and keeps one beside the card
        h.Generator.BeforeReplace = path => File.WriteAllText(path,
            BackFlowHost.Kettle.Replace("every month", $"every {++call + 1} months", StringComparison.Ordinal));
        Assert.Empty(await h.Directories.ConflictsAsync(h.Root, [h.Personal, h.Work], None));

        var skipped = await HubChangeAsync(h);

        var reason = Assert.Single(skipped).Reason;
        Assert.Contains(MemoryFiles.KeptSuffix, reason, StringComparison.Ordinal);
        var kept = Assert.Single(Directory.GetFiles(h.Root, "*" + MemoryFiles.KeptSuffix));
        var conflict = Assert.Single(await h.Directories.ConflictsAsync(h.Root, [h.Personal, h.Work], None));
        Assert.StartsWith(FileConflict.ContentKept, conflict.Notice, StringComparison.Ordinal);
        Assert.Contains(kept, conflict.Notice, StringComparison.OrdinalIgnoreCase);
        Assert.Equal((null, null), (conflict.HubFact, conflict.FileFact));
        Assert.EndsWith("kettle.md", conflict.Card, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task HeldOpenFile_WriteFailsCleanly()
    {
        await using var h = await FlippedAsync();
        IReadOnlyList<SkippedWrite> skipped;
        using (new FileStream(h.PathOf("kettle.md"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (!OperatingSystem.IsWindows())
                Assert.Skip("a read lock that stops a replace is a Windows behaviour");
            skipped = await HubChangeAsync(h);
        }

        Assert.Contains("cannot be written", Assert.Single(skipped).Reason, StringComparison.Ordinal);
        Assert.Equal(BackFlowHost.Kettle, File.ReadAllText(h.PathOf("kettle.md")));
        Assert.Empty(h.StrayFiles());
    }

    [Fact]
    public async Task WritePass_SweepsOnlyTheHubsOwnOldTemporaryFiles()
    {
        await using var h = await FlippedAsync();
        var old = DateTime.UtcNow - MemoryFiles.OrphanAge - TimeSpan.FromMinutes(1);

        string File_(string name, DateTime? at = null)
        {
            var path = h.PathOf(name);
            File.WriteAllText(path, "x");
            if (at is { } t)
                File.SetLastWriteTimeUtc(path, t);
            return path;
        }

        var orphan = File_($".kettle.md.{Guid.NewGuid():N}.aghub-tmp", old);
        var fresh = File_($".kettle.md.{Guid.NewGuid():N}.aghub-tmp");
        var notOurs = File_(".kettle.md.notahexguid.aghub-tmp", old);
        var upper = File_($".kettle.md.{Guid.NewGuid():N}".ToUpperInvariant() + ".aghub-tmp", old);
        var kept = File_($".kettle.md.{Guid.NewGuid():N}.aghub-kept", old);
        await h.Directories.WriteAsync(h.Root, ChangeContext.Hub, None);
        Assert.Equal((false, true, true, true, true),
            (File.Exists(orphan), File.Exists(fresh), File.Exists(notOurs), File.Exists(upper), File.Exists(kept)));
    }

    [Theory]
    [InlineData(".kettle.md.0123456789abcdef0123456789abcdef.aghub-tmp", true)]
    [InlineData(".probe.0123456789abcdef0123456789abcdef.aghub-tmp", true)]
    [InlineData("kettle.md.0123456789abcdef0123456789abcdef.aghub-tmp", false)]
    [InlineData("..0123456789abcdef0123456789abcdef.aghub-tmp", false)]
    [InlineData(".kettle.md.0123456789abcdef0123456789abcde.aghub-tmp", false)]
    [InlineData(".kettle.md.0123456789abcdef0123456789abcdeg.aghub-tmp", false)]
    [InlineData(".kettle.md.0123456789abcdef0123456789abcdef.aghub-tmp.md", false)]
    public void OwnTempPattern(string name, bool own)
    {
        Assert.Equal(own, MemoryFiles.IsOwnTemp(name));
    }

    [Fact]
    public async Task Flip_RefusedWhenTheCardFileCannotBeReplaced()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "access control lists are checked on Windows");
        await using var h = await BackFlowHost.CreateAsync();
        await h.ImportAsync();
        // the card may be opened for writing, but neither it nor its directory lets it be deleted: a replace over it fails
        using (OperatingSystem.IsWindows() ? DenyDelete(h.PathOf("kettle.md"), h.Root) : null)
        {
            var refused =
                await Assert.ThrowsAsync<RefusedException>(() =>
                    h.Directories.FlipAsync(h.Root, ChangeContext.Owner, None));
            Assert.Contains("cannot write", refused.Message, StringComparison.Ordinal);
        }

        Assert.Equal(DirectoryState.Shadow, (await h.Directories.ListAsync(None)).Single().State);
        Assert.Empty(h.StrayFiles());
    }

    [SupportedOSPlatform("windows")]
    private static Undo DenyDelete(string file, string directory)
    {
        var me = WindowsIdentity.GetCurrent().User!;
        var onFile = new FileSystemAccessRule(me, FileSystemRights.Delete, AccessControlType.Deny);
        var onDir = new FileSystemAccessRule(me, FileSystemRights.DeleteSubdirectoriesAndFiles, InheritanceFlags.None,
            PropagationFlags.None, AccessControlType.Deny);
        var f = new FileInfo(file);
        var d = new DirectoryInfo(directory);
        var fs = f.GetAccessControl();
        fs.AddAccessRule(onFile);
        f.SetAccessControl(fs);
        var ds = d.GetAccessControl();
        ds.AddAccessRule(onDir);
        d.SetAccessControl(ds);
        return new Undo(() =>
        {
            var fs2 = f.GetAccessControl();
            fs2.RemoveAccessRule(onFile);
            f.SetAccessControl(fs2);
            var ds2 = d.GetAccessControl();
            ds2.RemoveAccessRule(onDir);
            d.SetAccessControl(ds2);
        });
    }

    private sealed class Undo(Action undo) : IDisposable
    {
        public void Dispose()
        {
            undo();
        }
    }
}