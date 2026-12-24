using System.Text.Json.Nodes;
using AgentsHub.Install.Flip;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Tests.Fakes.Grants;
using static AgentsHub.Install.Tests.Fakes.Grants.GrantWorld;

namespace AgentsHub.Install.Tests;

/// <summary>Removing the logged grants, up to the golden live log revoked row by row.</summary>
public sealed class GrantRemovalTests
{
    private static readonly Dictionary<string, Action> Rows = new(StringComparer.Ordinal)
    {
        ["removal newest first, a read row on a gone path dropped, file deleted"] = RemovalNewestFirst,
        ["a gone path: a read row dropped, a flip row and an unreadable row kept and named"] = GonePathKeepsFlipAndUnknown,
        ["a row that cannot be removed remains"] = RemovalRemains,
        ["revoke removes exactly the spec's rights and inheritance"] = RevokeExact,
        ["unknown spec or kind: never revoked by guess"] = UnknownRowRemains,
        ["golden log: read rows revoked exactly, flip rows kept intact"] = GoldenLogRowsRevoked,
        ["golden log: dry run lines equal the golden uninstall"] = GoldenLogDryRunEqualsGolden,
        ["golden log, keep-flip-grants with the flip revoker: flips and the reads they need kept"] = KeepFlipGrantsWithFlipRevoker,
    };

    public static TheoryData<string> RowNames => new(Rows.Keys);

    [Theory]
    [MemberData(nameof(RowNames))]
    public void EveryRemovalRow_RemovesExactlyTheLoggedGrants(string row)
    {
        Assert.True(Rows.TryGetValue(row, out var check), row);
        check();
    }
    private static void RemovalNewestFirst()
    {
        var w = new GrantWorld();
        Applied(w, Options());
        var log = InstallLog.Read(w.Fake.Machine.Files, LogPath);
        w.Fake.Files.DeleteTree(Root1);
        var run = GrantRemover.Remove(w.Guard, log, _ => true, true);
        Assert.Equal(
            [
                $@"removed the owner's user's readexecute grant from {DataDir}\bin", $"grant on {Root1}: the path is gone, nothing to remove",
                $"removed the hub account's read grant from {Root0}",
            ],
            run.Lines);
        Assert.Equal($"acl revoke {DataDir}\\bin {Owner} Allow 0x1200A9 ObjectInherit, ContainerInherit",
            w.Fake.Log.Writes.First(c => c.StartsWith("acl revoke", StringComparison.Ordinal)), StringComparer.Ordinal);
        Assert.Null(w.Fake.Files.Stat(LogPath));
    }

    private static void RemovalRemains()
    {
        var w = new GrantWorld();
        Applied(w, Options());
        // the real access-control adapter throws Win32Exception; removal goes on past it (newest first: bin, Root1, Root0)
        w.Fake.Log.Fail($"acl revoke {Root1} {Account} Allow 0x120089 ObjectInherit, ContainerInherit",
            c => new System.ComponentModel.Win32Exception(5, "access denied: " + c));
        var run = GrantRemover.Remove(w.Guard, InstallLog.Read(w.Fake.Machine.Files, LogPath), _ => true, true);
        Assert.Contains(run.Lines, l => l.StartsWith($"REMAINS: grant on {Root1} (access denied: acl revoke", StringComparison.Ordinal));
        Assert.Contains($"removed the hub account's read grant from {Root0}", run.Lines, StringComparer.Ordinal);
        Assert.Equal("a grant remains", run.Failure);
        Assert.Equal([Root1], w.LogRows().Select(r => (string)r!["path"]!), StringComparer.Ordinal);
    }

    private static void RevokeExact()
    {
        var w = new GrantWorld();
        w.Dir(Root0, dacl: [Allow(Account, GrantSpec.ReadMask | 0x2), .. Closed()]);
        w.WriteLog(LogJson(Row(Root0, Account, "directory", "read", "(OI)(CI)R"), Row(Root1, Account, "files", "read", "(OI)(NP)R")));
        w.Dir(Root1, dacl: [Allow(Account, GrantSpec.ReadMask, AceInheritance.ObjectInherit | AceInheritance.NoPropagateInherit)]);
        GrantRemover.Remove(w.Guard, InstallLog.Read(w.Fake.Machine.Files, LogPath), _ => true, true);
        Assert.Equal(Allow(Account, 0x100002), w.Dacl(Root0)[0]); // the rest keeps Synchronize
        Assert.Contains($"acl revoke {Root1} {Account} Allow 0x120089 ObjectInherit, NoPropagateInherit", w.Fake.Log.Writes, StringComparer.Ordinal);
        Assert.Empty(w.Dacl(Root1));
    }

    private static void GonePathKeepsFlipAndUnknown()
    {
        var w = new GrantWorld();
        const string read = Profile + @"\.claude\projects\p7\memory";
        const string flip = Profile + @"\.claude\projects\p8\memory";
        const string unknown = Profile + @"\.claude\projects\p9\memory";
        w.WriteLog(LogJson(Row(read, Account, "directory", "read", "(OI)(CI)R"), Row(flip, Account, "directory", "modify", "(OI)(CI)M"),
            Row(unknown, Account, "registry", "read", "(OI)(CI)R")));
        List<string> revoked = [];
        var run = GrantRemover.Remove(w.Guard, InstallLog.Read(w.Fake.Machine.Files, LogPath), _ => true, true, r =>
        {
            revoked.Add(r.Path);
            return [];
        });
        // the moved tree keeps its Modify entry, so its record stays; an unknown kind is never dropped by guess
        Assert.Equal([flip, unknown], w.LogRows().Select(r => (string)r!["path"]!), StringComparer.Ordinal);
        Assert.Contains($"grant on {read}: the path is gone, nothing to remove", run.Lines, StringComparer.Ordinal);
        Assert.Single(run.Lines, l => l.StartsWith($"REMAINS: grant on {flip} (a flip grant whose directory is gone", StringComparison.Ordinal));
        Assert.Single(run.Lines, l => l.StartsWith($"REMAINS: grant on {unknown} (its kind 'registry'", StringComparison.Ordinal));
        Assert.Empty(revoked);
        Assert.Equal("a grant remains", run.Failure);
    }

    private static void UnknownRowRemains()
    {
        var w = new GrantWorld();
        w.WriteLog(LogJson(Row(Root0, Account, "directory", "read", "(OI)(CI)F"), Row(Root1, Account, "registry", "read", "(OI)(CI)R")));
        var run = GrantRemover.Remove(w.Guard, InstallLog.Read(w.Fake.Machine.Files, LogPath), _ => true, true);
        Assert.Equal(2, run.Lines.Count(l => l.StartsWith("REMAINS", StringComparison.Ordinal)));
        Assert.Equal(2, w.LogRows().Count);
        Assert.DoesNotContain(w.Fake.Log.Writes, c => c.StartsWith("acl", StringComparison.Ordinal));
        Assert.Null(GrantSpec.Find("(OI)(CI)F"));
    }

    private static void GoldenLogRowsRevoked()
    {
        var w = GoldenLogMachine(out var original);
        var run = GrantRemover.Remove(w.Guard, InstallLog.Read(w.Fake.Machine.Files, LogPath), _ => true, true);
        var reads = original.Where(r => !Is(r, "right", "modify")).ToList();
        Assert.Equal(24, reads.Count);
        Assert.Equal(reads.AsEnumerable().Reverse().Select(Revoke), w.Fake.Log.Writes.Where(c => c.StartsWith("acl revoke", StringComparison.Ordinal)), StringComparer.Ordinal);
        var flipped = original.Where(r => Is(r, "right", "modify")).Select(r => (string)r!["path"]!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.All(reads.Where(r => !flipped.Contains((string)r!["path"]!)), r => Assert.Empty(w.Dacl((string)r!["path"]!)));
        // the flip rows go to the flip verbs: kept byte for byte
        var kept = w.LogRows();
        Assert.Equal(16, kept.Count);
        Assert.All(kept.Zip(original.Where(r => Is(r, "right", "modify"))), p => Assert.True(JsonNode.DeepEquals(p.First, p.Second)));
        Assert.Equal(16, run.Lines.Count(l => l.Contains("a flip grant: revoked by flip-revoke", StringComparison.Ordinal)));
    }

    private static void GoldenLogDryRunEqualsGolden()
    {
        var w = GoldenLogMachine(out var original);
        var flipped = original.Where(r => Is(r, "right", "modify")).Select(r => (string)r!["path"]!).ToList();
        // the rows the uninstall with -KeepFlipGrants removes: a read grant on no flipped directory nor above one
        var run = GrantRemover.Remove(w.Guard, InstallLog.Read(w.Fake.Machine.Files, LogPath),
            r => !Same(r.Right, "modify") && !flipped.Any(f => f.Equals(r.Path, StringComparison.OrdinalIgnoreCase) ||
                                                          f.StartsWith(r.Path + "\\", StringComparison.OrdinalIgnoreCase)), false);
        var golden = System.IO.File.ReadAllLines(Golden("dry-run", "uninstall-service.keep-flip-grants.txt"))
            .Where(l => l.StartsWith("would remove", StringComparison.Ordinal) && l.Contains(" grant (", StringComparison.Ordinal));
        Assert.Equal(golden, run.Lines, StringComparer.Ordinal);
        Assert.Empty(w.Fake.Log.Writes);
    }

    private static void KeepFlipGrantsWithFlipRevoker()
    {
        var w = GoldenLogMachine(out var original);
        var log = InstallLog.Read(w.Fake.Machine.Files, LogPath);
        var flips = original.Where(r => Is(r, "right", "modify")).ToList();
        var flipped = flips.Select(r => (string)r!["path"]!).ToList();
        // the read rows on no flipped directory nor above one: the only rows the uninstall with --keep-flip-grants removes
        var removed = original.Where(r => !Is(r, "right", "modify") && !flipped.Exists(f => f.Equals((string)r!["path"]!, StringComparison.OrdinalIgnoreCase) ||
                                                                                       f.StartsWith((string)r["path"]! + "\\", StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var run = GrantRemover.Remove(w.Guard, log, KeepFlipGrants.Filter(log), true, FlipRestore.Revoker(w.Guard));

        Assert.Equal((16, 24, 8), (flips.Count, original.Count - flips.Count, removed.Count));
        Assert.Null(run.Failure);
        Assert.Equal(removed.AsEnumerable().Reverse().Select(Revoke), w.Fake.Log.Writes.Where(c => c.StartsWith("acl", StringComparison.Ordinal)),
            StringComparer.Ordinal);
        Assert.Equal(original.Except(removed), w.LogRows(), JsonNode.DeepEquals);
    }
}
