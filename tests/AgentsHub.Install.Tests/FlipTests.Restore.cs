using AgentsHub.Install.Flip;
using AgentsHub.Install.Lock;
using AgentsHub.Install.Tests.Fakes.Flip;
using AgentsHub.Install.Tests.Fakes.Grants;
using static AgentsHub.Install.Tests.Fakes.Flip.FlipWorld;

namespace AgentsHub.Install.Tests;

/// <summary>Restore-access, flip-accept and the keep-flip-grants filter.</summary>
public sealed partial class FlipTests
{
    private static async Task RestoreAccessWritesAsync()
    {
        var w = World();
        var card = Root + "\\e\u2019card.md";
        w.Make(card);
        var before = Lists(w, card, E2);
        Flipped(w);
        w.Protect(card);
        Assert.Equal(VerbRun.Remains, (await RevokeAsync(w)).Exit);
        var sibling = w.Access(E2);
        var writes = w.Writes.Count;

        var dry = await RestoreAsync(w, card, 0, false);
        Assert.Equal(VerbRun.Clean, dry.Exit);
        Has(dry, $"would write the access list recorded before the flip grant to [{card}]: {before[card]}");
        Assert.Equal(writes, w.Writes.Count);

        var run = await RestoreAsync(w, card);

        Assert.Equal(VerbRun.Clean, run.Exit);
        Has(run, $"[restore] wrote the recorded access list to [{card}]");
        Assert.Equal(before[card], w.Access(card));
        Assert.Equal(sibling, w.Access(E2));
        Assert.DoesNotContain(w.Writes.Skip(writes), c => c.Contains(E2, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(VerbRun.Clean, (await RestoreAsync(w, card)).Exit);
        Assert.Equal(VerbRun.Clean, (await RevokeAsync(w)).Exit);
        Assert.Empty(FlipRows(w));
    }

    private static async Task RestoreAccessOwnerBackAsync()
    {
        var w = Flipped();
        w.Protect(E1);
        await RevokeAsync(w);
        w.Put(E1, Account, w.Access(E1), false);
        var writes = w.Writes.Count;

        var run = await RestoreAsync(w, E1);

        Assert.Equal(VerbRun.Clean, run.Exit);
        Assert.Contains($"acl set-owner {E1} {Owner}", w.Writes.Skip(writes), StringComparer.Ordinal);
        Assert.Equal(Owner, w.OwnerOf(E1));
    }

    private static async Task RestoreAccessRefusalsAsync()
    {
        var w = Flipped();
        w.Protect(E1);
        await RevokeAsync(w);
        w.Fake.Files.Delete(E2);
        var writes = w.Writes.Count;

        var relative = await RestoreAsync(w, @"memory\e1.md");
        var surrogate = await RestoreAsync(w, Root + "\\e\uD800.md");
        var unrecorded = await RestoreAsync(w, Root + @"\other.md");
        var gone = await RestoreAsync(w, E2);
        Assert.Equal(writes, w.Writes.Count);
        HeldLock(w);
        var held = await RestoreAsync(w, E1);

        Assert.Equal(VerbRun.Blocked, relative.Exit);
        Assert.Equal(VerbRun.Remains, surrogate.Exit);
        Has(surrogate, "holds a lone surrogate");
        Has(surrogate, "\\uD800");
        Assert.Equal(VerbRun.Remains, unrecorded.Exit);
        Has(unrecorded, "no flip grant in");
        Assert.Equal(VerbRun.Remains, gone.Exit);
        Has(gone, "no longer exists");
        Assert.Equal(VerbRun.Blocked, held.Exit);
        Has(held, "another run holds");
        Assert.DoesNotContain(w.Writes.Skip(writes), c => c.StartsWith("acl", StringComparison.Ordinal));
    }

    private static Task RestoreAccessNewestAsync()
    {
        var w = World();
        static string Record(string access) => $",\"before\":[{{\"path\":{Json(Root)},\"owner\":\"{Owner}\",\"access\":\"{RootAccess}\"}}," +
                                        $"{{\"path\":{Json(E1)},\"owner\":\"{Owner}\",\"access\":\"{access}\"}}],\"after\":null";
        w.Grants.WriteLog(GrantWorld.LogJson(
            GrantWorld.Row(Root, Account, "directory", "modify", "(OI)(CI)M", Record("D:AI(A;ID;FR;;;BA)")),
            GrantWorld.Row(Root, Account, "directory", "modify", "(OI)(CI)M", Record("D:AI(A;ID;FA;;;BA)"))));

        return RestoreNewestAsync(w);
    }

    private static async Task RestoreNewestAsync(FlipWorld w)
    {
        var run = await RestoreAsync(w, E1.ToUpperInvariant(), 0, false);

        Assert.Equal(VerbRun.Clean, run.Exit);
        Has(run, ": D:AI(A;ID;FA;;;BA)");
    }

    private static void KeepFilter()
    {
        var w = World();
        w.Grants.WriteLog(GrantWorld.LogJson(
            GrantWorld.Row(Root, Account, "directory", "read", "(OI)(CI)R"),
            GrantWorld.Row(Root, Account, "directory", "modify", "(OI)(CI)M"),
            GrantWorld.Row(GrantWorld.Root1, Account, "directory", "read", "(OI)(CI)R"),
            GrantWorld.Row(Sub, Account, "directory", "read", "(OI)(CI)R")));
        var log = w.Setup.ReadLog();

        var remove = KeepFlipGrants.Filter(log);

        Assert.Equal([false, false, true, true], log.Rows.Select(remove));
    }

    private static async Task EmptyValuesAsync()
    {
        var w = World();
        var calls = w.Fake.Log.Calls.Count;

        VerbRun[] runs =
        [
            Grant(w, true, ""), Grant(w, true, "  "),
            await RevokeAsync(w, 0, true, ""), await RestoreAsync(w, ""), await RestoreAsync(w, " "),
            FlipAcceptRun.Run(w.Setup, "", true),
        ];

        Assert.All(runs, r => Assert.Equal(VerbRun.Blocked, r.Exit));
        Assert.All(runs, r => Has(r, "the value given is empty"));
        Assert.Equal(calls, w.Fake.Log.Calls.Count);
        Assert.Empty(w.Asked);
    }

    private static async Task RestoreAccessGuardsAsync()
    {
        var w = Flipped();
        w.Protect(E1);
        await RevokeAsync(w);
        var writes = w.Writes.Count;

        var flipped = await RestoreAsync(w, E1, 3);
        var root = await RestoreAsync(w, Root);

        Assert.Equal(VerbRun.Remains, flipped.Exit);
        Has(flipped, "still flipped");
        Assert.Equal(VerbRun.Remains, root.Exit);
        Has(root, "is the flip directory itself");
        Assert.Equal(writes, w.Writes.Count);
    }

    private static async Task NoPasteCommandsAsync()
    {
        var w = World();
        w.Put(E1, Account, w.Access(E1), false);
        var refused = Grant(w);
        var revoke = await RevokeAsync(w);
        var flipped = Flipped();
        flipped.Protect(E1);
        var left = await RevokeAsync(flipped);

        IEnumerable<string> lines = [.. refused.Lines, .. revoke.Lines, .. left.Lines];
        Assert.NotEmpty(lines);
        Assert.DoesNotContain(lines, l => l.Contains("icacls", StringComparison.OrdinalIgnoreCase) ||
                                          l.Contains("install-service.ps1", StringComparison.OrdinalIgnoreCase));
    }

    private static void PathShownAsData()
    {
        Assert.Equal("[C:\\a\\u202Eb\\u2028c\\u200Bd\\u005Be\\u005D\\u0007]", PathData.Format("C:\\a\u202Eb\u2028c\u200Bd[e]\u0007"));
        Assert.Equal("[C:\\e\u2019card.md]", PathData.Format("C:\\e\u2019card.md"));
        Assert.True(PathData.HasLoneSurrogate("a\uDC00"));
        Assert.False(PathData.HasLoneSurrogate("a\U0001F600b"));
    }

    private static async Task RecordReadUnderLockAsync()
    {
        var w = Flipped();
        w.Protect(E1);
        await RevokeAsync(w);
        var from = w.Fake.Log.Calls.Count;

        await RestoreAsync(w, E1);

        var calls = w.Fake.Log.Calls.Skip(from).ToList();
        var locked = calls.FindIndex(c => c.StartsWith("file create-new " + InstallLock.PathIn(GrantWorld.DataDir), StringComparison.Ordinal));
        var read = calls.FindLastIndex(c => string.Equals(c, "file read " + GrantWorld.LogPath, StringComparison.Ordinal));
        var write = calls.FindIndex(c => c.StartsWith("acl write-entry", StringComparison.Ordinal));
        Assert.True(locked >= 0 && locked < read && read < write, string.Join('\n', calls));
    }

    private static async Task AcceptKeepsChangeAsync()
    {
        var w = Flipped();
        // the owner protects the card and drops the hub account's entry from it
        w.Protect(E1);
        w.Put(E1, Owner, string.Concat(Aces(w.Access(E1)).Where(a => !a.Contains(Account, StringComparison.Ordinal))).Insert(0, "D:PAI"), false);
        var card = w.Access(E1);
        var left = await RevokeAsync(w);
        Assert.Equal(VerbRun.Remains, left.Exit);

        var dry = FlipAcceptRun.Run(w.Setup, E1, false);
        var accepted = FlipAcceptRun.Run(w.Setup, E1, true);
        var revoke = await RevokeAsync(w);

        Assert.Equal(VerbRun.Clean, dry.Exit);
        Assert.Equal(VerbRun.Clean, accepted.Exit);
        Has(accepted, "accepted: the record of the flip grant");
        Assert.Equal(VerbRun.Clean, revoke.Exit);
        Assert.Equal(card, w.Access(E1));
        Assert.Empty(FlipRows(w));
    }
}
