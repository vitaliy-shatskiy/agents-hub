using System.Runtime.Versioning;
using AgentsHub.Install.FirstInstall;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>Protect, reset and reset below on real lists against icacls on a twin, and the undo of a close from its record.</summary>
[SupportedOSPlatform("windows")]
[Trait("Category", "Integration")] // starts icacls.exe
public sealed class CloseTests : IDisposable
{
    private const string Account = AclFolder.BackupOperators;
    private readonly WindowsAccessControl _acl = new();
    private readonly AclFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    // inheritance cut, exactly the given entries, the children's inherited entries follow
    [Fact]
    public async Task Protect_InheritingTree_HoldsWhatIcaclsInheritanceRLeaves()
    {
        var (ours, twin) = (_folder.Tree("1"), _folder.Tree("2"));
        var user = _folder.User.Value;

        _acl.Protect(ours, [WellKnown.Tree(WellKnownSids.LocalSystem, WellKnown.FullMask), WellKnown.Tree(user, WellKnown.FullMask), GrantSpec.TreeExecute.EntryFor(Account)]);
        // icacls puts each new entry before the last one
        await Icacls.RunAsync(_folder, twin, "/inheritance:r", "/grant:r", $"*{Account}:(OI)(CI)RX", $"*{user}:(OI)(CI)F", $"*{WellKnownSids.LocalSystem}:(OI)(CI)F");

        Assert.Equal(Sorted(twin), Sorted(ours));
        Assert.True(Stored.IsProtected(ours));
        Assert.Equal(
        [
            $"AccessAllowed|ObjectInherit, ContainerInherit|0x1F01FF|{WellKnownSids.LocalSystem}",
            $"AccessAllowed|ObjectInherit, ContainerInherit|0x1F01FF|{user}",
            $"AccessAllowed|ObjectInherit, ContainerInherit|0x1200A9|{Account}",
        ], Stored.Aces(ours));
    }

    [Fact]
    public async Task Reset_ProtectedFileWithOwnEntries_InheritsAsAfterIcaclsReset()
    {
        var (ours, twin) = (_folder.File("1.txt"), _folder.File("2.txt"));
        foreach (var file in (string[])[ours, twin])
            Stored.Write(file, $"D:P(D;;DC;;;BG)(A;;FA;;;{_folder.User})");

        _acl.Reset(ours);
        await Icacls.RunAsync(_folder, twin, "/reset");

        Assert.Equal(Stored.Aces(twin), Stored.Aces(ours));
        Assert.Equal(2, Stored.Aces(ours).Count(a => a.Contains("Inherited", StringComparison.Ordinal)));
        Assert.False(Stored.IsProtected(ours));
    }

    // the directory keeps its list, everything below inherits from it again
    [Fact]
    public async Task ResetBelow_ProtectedAndOwnEntriesBelow_TreeAsAfterIcaclsResetT()
    {
        var (ours, twin) = (_folder.Tree("1"), _folder.Tree("2"));
        foreach (var dir in (string[])[ours, twin])
        {
            Stored.Write(Path.Join(dir, "sub", "b.txt"), $"D:(A;;FA;;;BG)(A;;FA;;;{_folder.User})");
            Stored.Write(Path.Join(dir, "sub"), $"D:P(A;OICI;FA;;;{_folder.User})(A;;FR;;;BG)");
            Stored.Write(Path.Join(dir, "a.txt"), $"D:P(A;;FA;;;{_folder.User})");
            Stored.Write(dir, $"D:P(A;OICI;FA;;;{_folder.User})(A;OICI;0x1200a9;;;{Account})");
        }

        _acl.ResetBelow(ours);
        await Icacls.RunAsync(_folder, twin + @"\*", "/reset", "/T"); // no link in the twin; with /L icacls writes a directory's flags on a file's entries

        Assert.Equal(Stored.Tree(twin), Stored.Tree(ours));
        Assert.Equal(["AccessAllowed|Inherited|0x1F01FF|" + _folder.User, "AccessAllowed|Inherited|0x1200A9|" + Account],
            Stored.Aces(Path.Join(ours, "sub", "b.txt")));
    }

    [Fact]
    public void FoundSecurity_ClosedTreeWrittenBack_EveryListAsFound()
    {
        var dir = _folder.Tree("found");
        Stored.Write(Path.Join(dir, "a.txt"), $"D:P(A;;FA;;;{_folder.User})(A;;FR;;;BG)");
        // an own deny and an own allow entry in front of the inherited ones
        _acl.Grant(Path.Join(dir, "sub"), new AccessEntry(AclFolder.Guests, AceKind.Deny, 0x2, AceInheritance.None));
        _acl.Grant(Path.Join(dir, "sub"), GrantSpec.TreeModify.EntryFor(Account));
        var before = Stored.Tree(dir);
        Assert.Contains(Stored.Aces(dir), a => a.Contains("Inherited", StringComparison.Ordinal));
        var machine = InstallMachineFactory.Create();
        var journal = FirstInstallJournal.Begin(machine.Files, _acl, _folder.Under("first-install.json"));
        var records = FoundSecurity.Record(machine, journal, dir);

        _acl.Protect(dir, [WellKnown.Tree(_folder.User.Value, WellKnown.FullMask)]);
        _acl.ResetBelow(dir);
        Assert.NotEqual(before, Stored.Tree(dir));
        // the undo's order: last recorded first
        var lines = records.Reverse().SelectMany(r => FoundSecurity.Undo(machine, r)).ToList();

        Assert.Equal(before, Stored.Tree(dir));
        Assert.All(lines, l => Assert.StartsWith("undone:", l, StringComparison.Ordinal));
    }

    private static List<string> Sorted(string dir)
    {
        return [.. ((string[])["", "a.txt", "sub", @"sub\b.txt"]).SelectMany(n => Stored.Aces(Path.Join(dir, n)).Order(StringComparer.Ordinal).Prepend(n))];
    }
}
