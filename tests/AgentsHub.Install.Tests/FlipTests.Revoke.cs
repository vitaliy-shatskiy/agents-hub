using AgentsHub.Install.Flip;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Lock;
using AgentsHub.Install.Tests.Fakes.Flip;
using AgentsHub.Install.Tests.Fakes.Grants;
using static AgentsHub.Install.Tests.Fakes.Flip.FlipWorld;

namespace AgentsHub.Install.Tests;

/// <summary>Flip-revoke.</summary>
public sealed partial class FlipTests
{
    private static async Task StillFlippedRefusedAsync()
    {
        var w = Flipped();
        var writes = w.Writes.Count;
        var lists = Lists(w, Root, E1, E2, Sub, E3);

        var flipped = await RevokeAsync(w, 3);
        var unsure = await RevokeAsync(w, 1);
        var down = await FlipRevokeRun.RunAsync(w.Setup, (_, _) => throw new InvalidOperationException("no CLI at bin\\current"), Root, true, Ct);

        Assert.Equal(VerbRun.Remains, flipped.Exit);
        Has(flipped, "still flipped");
        Assert.Equal(VerbRun.Remains, unsure.Exit);
        Has(unsure, "exited 1: said no");
        Assert.Equal(VerbRun.Remains, down.Exit);
        Has(down, "no CLI at bin\\current");
        Assert.Equal(writes, w.Writes.Count);
        Assert.Equal(lists, Lists(w, Root, E1, E2, Sub, E3));
        Assert.Single(FlipRows(w));
        var none = World();
        Assert.Equal(VerbRun.Clean, (await RevokeAsync(none, 3)).Exit);
        Assert.Empty(none.Asked);
    }

    private static async Task RoundTripAsync()
    {
        var w = World();
        var before = Lists(w, Root, E1, E2, Sub, E3);
        Flipped(w);
        var writes = w.Writes.Count;

        var dry = await RevokeAsync(w, 0, false);
        Assert.Equal(VerbRun.Clean, dry.Exit);
        Has(dry, "would remove the hub account's modify grant ((OI)(CI)M)");
        Assert.Equal(writes, w.Writes.Count);

        var run = await RevokeAsync(w);

        Assert.Equal(VerbRun.Clean, run.Exit);
        Assert.Contains($"acl write-propagated {Root} {RootAccess}", w.Writes, StringComparer.Ordinal);
        Assert.Equal(before, Lists(w, Root, E1, E2, Sub, E3));
        Assert.Empty(FlipRows(w));
        Assert.Null(w.Fake.Files.Stat(InstallLock.PathIn(GrantWorld.DataDir)));
        var again = await RevokeAsync(w);
        Assert.Equal(VerbRun.Clean, again.Exit);
        Has(again, "nothing to remove");
    }

    private static async Task ProtectedCardLeftAsync()
    {
        var w = Flipped();
        w.Protect(E1);
        var card = w.Access(E1);

        var run = await RevokeAsync(w);
        var second = await RevokeAsync(w);

        Assert.Equal(VerbRun.Remains, run.Exit);
        Has(run, $"REMAINS: [{E1}] is left as it is now: its protection or its own entries changed while flipped");
        Has(run, "aghub install restore-access");
        Has(run, $"REMAINS: {E1}: an allow entry of the hub account with write rights (0x1301BF, its own)");
        Assert.Equal(card, w.Access(E1));
        Assert.Single(FlipRows(w));
        Assert.Equal(VerbRun.Remains, second.Exit);
        Has(second, $"REMAINS: [{E1}] is left as it is now");
    }

    private static async Task ChangedDirectoryRefusedAsync()
    {
        var w = Flipped();
        w.Put(Root, Owner, RootAccess.Replace("D:AI", "D:AI(A;OICI;FR;;;S-1-5-32-545)", StringComparison.Ordinal), true);

        var writes = w.Writes.Count;
        var run = await RevokeAsync(w);

        Assert.Equal(VerbRun.Remains, run.Exit);
        Has(run, "its access list changed since the grant");
        Assert.DoesNotContain(w.Writes.Skip(writes), c => c.StartsWith("acl write", StringComparison.Ordinal));
        Assert.Single(FlipRows(w));
    }

    private static async Task CutShortRevokeFinishesAsync()
    {
        var w = World();
        var before = Lists(w, Root, E1, E2, Sub, E3);
        Flipped(w);
        w.Put(Root, Owner, RootAccess, true);

        var writes = w.Writes.Count;
        var run = await RevokeAsync(w);

        Assert.Equal(VerbRun.Clean, run.Exit);
        Assert.DoesNotContain(w.Writes.Skip(writes), c => c.StartsWith("acl write-propagated", StringComparison.Ordinal));
        Assert.Contains(w.Writes, c => c.StartsWith("acl write-entry " + E3, StringComparison.Ordinal));
        Assert.Equal(before, Lists(w, Root, E1, E2, Sub, E3));
        Assert.Empty(FlipRows(w));
    }

    private static async Task OwnersBackAsync()
    {
        var w = Flipped();
        w.Put(E1, Account, w.Access(E1), false);
        var made = Root + @"\made.md";
        w.Make(made, owner: Account);

        await RevokeAsync(w);
        // Windows propagates the directory's list to the card made while flipped; the fake leaves that to the test
        w.Propagate(Root);
        var finish = await RevokeAsync(w);

        Assert.Contains($"acl set-owner {E1} {Owner}", w.Writes, StringComparer.Ordinal);
        Assert.Contains($"acl set-owner {made} {Owner}", w.Writes, StringComparer.Ordinal);
        Assert.Equal(Owner, w.OwnerOf(E1));
        Assert.Equal(Owner, w.OwnerOf(made));
        Assert.Equal(VerbRun.Clean, finish.Exit);
        Assert.Empty(FlipRows(w));
    }

    private static async Task IncompleteRecordRefusedAsync()
    {
        var w = Flipped();
        var log = w.Setup.ReadLog();
        log.Rows[0].Node["after"] = null;
        log.Save();

        var writes = w.Writes.Count;
        var run = await RevokeAsync(w);

        Assert.Equal(VerbRun.Remains, run.Exit);
        Has(run, "the record of the grant is not complete (a run cut short): run flip-grant again");
        Assert.DoesNotContain(w.Writes.Skip(writes), c => c.StartsWith("acl write", StringComparison.Ordinal));
    }

    private static async Task ProtectedSubdirectoryNamedAsync()
    {
        var w = Flipped();
        var made = Root + @"\made";
        w.Make(made, true);
        w.Make(made + @"\x.md");
        w.Protect(made);
        w.Propagate(made);

        var run = await RevokeAsync(w);

        Assert.Equal(VerbRun.Remains, run.Exit);
        Has(run, $"REMAINS: {made}: an allow entry of the hub account with write rights (0x1301BF, its own)");
        Has(run, $"REMAINS: {made}\\x.md: an allow entry of the hub account with write rights (0x1301BF, inherited)");
        Assert.Single(FlipRows(w));
    }

    private static async Task UnreadableNamedAsync()
    {
        var w = Flipped();
        w.Fake.Log.Fail("acl read " + E2, c => new UnauthorizedAccessException(c));
        w.Fake.Log.Fail("file list " + Sub, c => new UnauthorizedAccessException(c));

        var run = await RevokeAsync(w);

        Assert.Equal(VerbRun.Remains, run.Exit);
        Has(run, $"REMAINS: {E2}: its access list cannot be read");
        Has(run, $"REMAINS: {Sub}: what is in it cannot be listed");
        Assert.Single(FlipRows(w));
    }

    private static async Task NoRecordResidueAsync()
    {
        var w = World();
        w.Put(E1, Account, w.Access(E1), false);

        var run = await RevokeAsync(w);
        var clean = await RevokeAsync(World());

        Assert.Equal(VerbRun.Remains, run.Exit);
        Has(run, $"no Modify grant on {Root} is in {GrantWorld.LogPath}: nothing to remove");
        Has(run, $"REMAINS: {E1}: the hub account owns it");
        Has(run, "no record covers these");
        Assert.DoesNotContain(w.Writes, c => c.StartsWith("acl", StringComparison.Ordinal));
        Assert.Equal(VerbRun.Clean, clean.Exit);
    }

    private static async Task RevokeBlockedAsync()
    {
        var w = Flipped();
        var writes = w.Writes.Count;
        var relative = await RevokeAsync(w, 0, true, @"memory");
        HeldLock(w);
        var held = await RevokeAsync(w);

        Assert.Equal(VerbRun.Blocked, relative.Exit);
        Has(relative, "is not a full path");
        Assert.Equal(VerbRun.Blocked, held.Exit);
        Assert.DoesNotContain(w.Writes.Skip(writes), c => c.StartsWith("acl", StringComparison.Ordinal));
        Assert.Single(FlipRows(w));
    }

    private static async Task GoldenRecordsAsync()
    {
        var w = new FlipWorld();
        var json = Placeholders(await File.ReadAllTextAsync(GrantWorld.Golden("live", "install-log.json"), Ct));
        w.Grants.WriteLog(json);
        var flips = w.Setup.ReadLog().Rows.Where(FlipRecord.IsFlip).ToList();
        Assert.Equal(16, flips.Count);
        var recorded = flips.Where(r => FlipRecord.Before(r) is not null && FlipRecord.After(r) is not null).ToList();
        Assert.Equal(15, recorded.Count);
        var bare = Assert.Single(flips, r => FlipRecord.Before(r) is null);
        foreach (var row in recorded)
        {
            var before = FlipRecord.Before(row)!; // recorded rows have one
            foreach (var entry in before)
                w.Put(entry.Path, entry.Owner, entry == before[0] ? FlipRecord.After(row)! : entry.Access,
                    before.Any(e => e.Path.StartsWith(entry.Path + "\\", StringComparison.OrdinalIgnoreCase)));
        }

        w.Put(bare.Path, Owner, RootAccess, true);
        foreach (var row in recorded)
        {
            var run = await RevokeAsync(w, 0, true, row.Path);
            Assert.True(run.Exit == VerbRun.Clean, string.Join('\n', run.Lines));
            Assert.All(FlipRecord.Before(row)!, e => Assert.Equal(e.Access, w.Access(e.Path))); // recorded rows have one
        }

        var kept = await RevokeAsync(w, 0, true, bare.Path);
        Assert.Equal(VerbRun.Remains, kept.Exit);
        Has(kept, "no record of the access lists before the grant");
        Assert.Single(FlipRows(w));
    }

    private static async Task RecordContainedAsync()
    {
        var w = World();
        var outside = GrantWorld.Root1 + @"\x.md";
        w.Put(outside, Owner, "D:AI(A;ID;FA;;;BA)", false);
        w.Grants.Junction(Root + @"\j", GrantWorld.Root1);
        var behind = Root + @"\j\deep.md";
        var after = RootAccess.Replace(";FR;", ";0x1301bf;", StringComparison.Ordinal);
        w.Put(Root, Owner, after, true);
        static string Entry(string path) => $"{{\"path\":{Json(path)},\"owner\":\"{Owner}\",\"access\":\"D:AI(A;ID;FR;;;BA)\"}}";
        w.Grants.WriteLog(GrantWorld.LogJson(GrantWorld.Row(Root, Account, "directory", "modify", "(OI)(CI)M",
            $",\"before\":[{{\"path\":{Json(Root)},\"owner\":\"{Owner}\",\"access\":\"{RootAccess}\"}},{Entry(outside)},{Entry(behind)}],\"after\":\"{after}\"")));

        var run = await RevokeAsync(w);
        var restoreOutside = await RestoreAsync(w, outside);
        var restoreBehind = await RestoreAsync(w, behind);

        Assert.Equal(VerbRun.Remains, run.Exit);
        Has(run, $"REMAINS: [{outside}] is left as it is: it lies outside the flip directory");
        Has(run, $"REMAINS: [{behind}] is left as it is: [{Root}\\j] on the way to it is a link now");
        Assert.DoesNotContain(w.Writes, c => c.StartsWith("acl write-entry", StringComparison.Ordinal));
        Assert.Equal("D:AI(A;ID;FA;;;BA)", w.Access(outside));
        Assert.Single(FlipRows(w));
        Assert.Equal(VerbRun.Remains, restoreOutside.Exit);
        Assert.Equal(VerbRun.Remains, restoreBehind.Exit);
        Has(restoreBehind, "is a link now");
    }

    private static async Task DirectoryRedirectedAsync()
    {
        var w = Flipped();
        w.Grants.Junction(Root, GrantWorld.Root1);
        var writes = w.Writes.Count;

        var run = await RevokeAsync(w);

        Assert.Equal(VerbRun.Remains, run.Exit);
        Has(run, "lies behind the link");
        Assert.DoesNotContain(w.Writes.Skip(writes), c => c.StartsWith("acl", StringComparison.Ordinal));
        Assert.Single(FlipRows(w));
    }

    private static async Task GroupEntryNamedAsync()
    {
        var w = Flipped();
        var made = Root + @"\group.md";
        w.Make(made, own: "(A;;FA;;;WD)");

        var run = await RevokeAsync(w);
        w.Propagate(Root);
        var again = await RevokeAsync(w);

        Assert.Equal(VerbRun.Remains, run.Exit);
        Has(again, $"REMAINS: {made}: made while flipped, with entries of its own ((A;;FA;;;WD))");
        Assert.Equal(VerbRun.Remains, again.Exit);
        Assert.Single(FlipRows(w));
    }

    private static async Task MovedDirectoryKeptAsync()
    {
        var w = Flipped();
        w.Fake.Files.Move(Root, Root + "-moved");
        var writes = w.Writes.Count;

        var run = await RevokeAsync(w);

        Assert.Equal(VerbRun.Remains, run.Exit);
        Has(run, "the path is gone (moved or renamed?)");
        Assert.Single(FlipRows(w));
        Assert.Equal(writes + 2, w.Writes.Count); // the lock taken and released, nothing else
    }

    private static void NoAclAndShare()
    {
        var w = World();
        w.Put(E1, Owner, "D:NO_ACCESS_CONTROL", false);
        var refused = Grant(w);
        var share = World();
        share.Fake.Links.SetFinalPath(Root, @"\\?\UNC\server\share\memory");

        var plan = FlipGrants.Plan(share.Grants.Guard, Root, Roots, Account, [Account]);

        Assert.Equal(VerbRun.Blocked, refused.Exit);
        Has(refused, $"{E1}: it has no access list");
        Assert.Equal(GrantAction.Skip, plan.Grant.Action);
        Assert.Contains(@"lies on a share or device (\\server\share\memory)", plan.Grant.Reason, StringComparison.Ordinal);
    }
}
