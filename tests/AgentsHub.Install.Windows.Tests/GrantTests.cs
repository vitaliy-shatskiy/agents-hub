using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>Grants, exact revokes and removals on real lists, against what icacls or .NET leaves on a twin.</summary>
[SupportedOSPlatform("windows")]
[Trait("Category", "Integration")] // starts icacls.exe
public sealed class GrantTests : IDisposable
{
    private const string Account = AclFolder.BackupOperators;
    private const int Synchronize = 0x100000;
    private readonly WindowsAccessControl _acl = new();
    private readonly AclFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    // the masks and flags icacls writes for the specs, on a path with spaces and non-ASCII letters
    [Theory]
    [InlineData("(OI)(CI)R")]
    [InlineData("(OI)(NP)R")]
    [InlineData("(OI)(CI)RX")]
    [InlineData("(OI)(CI)M")]
    public async Task Grant_DirectorySpec_TreeHoldsWhatIcaclsGrantLeaves(string spec)
    {
        var (ours, twin) = (_folder.Tree("été mapp 1"), _folder.Tree("été mapp 2"));

        _acl.Grant(ours, Spec(spec).EntryFor(Account));
        await Icacls.RunAsync(_folder, twin, "/grant", $"*{Account}:{spec}");

        AssertSameEntries(twin, ours);
        Assert.Contains(Stored.OwnAces(ours), a => a.EndsWith($"|0x{Spec(spec).Mask:X}|{Account}", StringComparison.Ordinal));
        Assert.Equal(Synchronize, Spec(spec).Mask & Synchronize);
    }

    [Fact]
    public async Task Grant_FileSpec_FileHoldsWhatIcaclsGrantLeaves()
    {
        var (ours, twin) = (_folder.File("1.txt"), _folder.File("2.txt"));

        _acl.Grant(ours, GrantSpec.File.EntryFor(Account));
        await Icacls.RunAsync(_folder, twin, "/grant", $"*{Account}:R");

        Assert.Equal([$"AccessAllowed|None|0x120089|{Account}"], Stored.OwnAces(ours));
        Assert.Equal(Stored.Aces(twin), Stored.Aces(ours));
    }

    // icacls /grant merges into the SID's entry of that inheritance
    [Fact]
    public async Task Grant_SidHasAnEntry_MergesAsIcaclsGrant()
    {
        var (ours, twin) = (_folder.Tree("1"), _folder.Tree("2"));
        foreach (var dir in (string[])[ours, twin])
            Stored.Write(dir, $"D:P(D;;DC;;;BG)(A;OICI;FR;;;{Account})(A;OICI;FA;;;{_folder.User})");

        _acl.Grant(ours, GrantSpec.TreeExecute.EntryFor(Account));
        await Icacls.RunAsync(_folder, twin, "/grant", $"*{Account}:(OI)(CI)RX");

        Assert.Equal(Stored.Tree(twin), Stored.Tree(ours));
    }

    [Fact]
    public void Grant_ListInUnsortedOrder_OnlyTheMergedEntryChanges()
    {
        var dir = _folder.Dir("d");
        // the deny entry after allow entries: an order Windows tools never write, and sorting would change
        Stored.Write(dir, $"D:P(A;OICI;FA;;;{_folder.User})(A;OICI;FR;;;{Account})(D;;DC;;;BG)(A;;FR;;;SY)");
        var before = Stored.Aces(dir);

        _acl.Grant(dir, GrantSpec.TreeExecute.EntryFor(Account));

        Assert.Equal([before[0], $"AccessAllowed|ObjectInherit, ContainerInherit|0x1200A9|{Account}", before[2], before[3]],
            Stored.Aces(dir));
    }

    // a recorded deny entry goes back through Grant when a first install is undone
    [Fact]
    public void Grant_DenyEntry_WrittenAsDeny()
    {
        var dir = _folder.Dir("d");

        _acl.Grant(dir, new AccessEntry(AclFolder.Guests, AceKind.Deny, 0x2, AceInheritance.None));

        Assert.Equal([$"AccessDenied|None|0x2|{AclFolder.Guests}"], Stored.OwnAces(dir));
    }

    // icacls /grant:r keeps the SID's deny entry and replaces its allow entry
    [Fact]
    public async Task GrantReplacing_SidHasDenyAndAllow_LeavesWhatIcaclsGrantRLeaves()
    {
        var (ours, twin) = (_folder.Tree("1"), _folder.Tree("2"));
        foreach (var dir in (string[])[ours, twin])
            Stored.Write(dir, $"D:P(D;OICI;DC;;;{Account})(A;OICI;0x1301bf;;;{Account})(A;OICI;FA;;;{_folder.User})(A;;FR;;;BG)");

        _acl.GrantReplacing(ours, GrantSpec.TreeExecute.EntryFor(Account));
        await Icacls.RunAsync(_folder, twin, "/grant:r", $"*{Account}:(OI)(CI)RX");

        Assert.Equal(Stored.Tree(twin), Stored.Tree(ours));
        Assert.Equal($"AccessDenied|ObjectInherit, ContainerInherit|0x2|{Account}", Stored.Aces(ours)[0]);
        Assert.Equal($"AccessAllowed|ObjectInherit, ContainerInherit|0x1200A9|{Account}", Stored.Aces(ours)[1]);
    }

    // read and execute only: icacls /grant:r leaves the SID's allow entries of another inheritance, the port does not
    [Fact]
    public void GrantReplacing_AllowEntryOfAnotherInheritance_GoesToo()
    {
        var dir = _folder.Dir("d");
        Stored.Write(dir, $"D:P(A;;0x1301bf;;;{Account})(A;OICI;FR;;;{Account})(A;OICI;FA;;;{_folder.User})");

        _acl.GrantReplacing(dir, GrantSpec.TreeExecute.EntryFor(Account));

        Assert.Equal($"AccessAllowed|ObjectInherit, ContainerInherit|0x1200A9|{Account}",
            Assert.Single(Stored.Aces(dir), a => a.EndsWith(Account, StringComparison.Ordinal)));
    }

    // as Get-Acl, RemoveAccessRule, Set-Acl: an entry that got more keeps the rest and Synchronize
    [Fact]
    public void Revoke_EntryGotMore_KeepsTheRestAsRemoveAccessRule()
    {
        var (ours, twin) = (_folder.Tree("1"), _folder.Tree("2"));
        foreach (var dir in (string[])[ours, twin])
            Stored.Write(dir, $"D:P(D;;DC;;;BG)(A;OICI;0x1301bf;;;{Account})(A;OICI;FA;;;{_folder.User})");

        _acl.Revoke(ours, GrantSpec.Tree.EntryFor(Account));
        RemoveAccessRule(twin, FileSystemRights.Read | FileSystemRights.Synchronize);

        Assert.Contains($"AccessAllowed|ObjectInherit, ContainerInherit|0x110136|{Account}", Stored.Aces(ours), StringComparer.Ordinal);
        Assert.Equal(Stored.Tree(twin), Stored.Tree(ours));
    }

    // Synchronize alone opens nothing
    [Fact]
    public void Revoke_OnlySynchronizeWouldStay_EntryGoes()
    {
        var dir = _folder.Tree("d");
        Stored.Write(dir, $"D:P(A;OICI;FR;;;{Account})(A;OICI;FA;;;{_folder.User})");

        _acl.Revoke(dir, GrantSpec.TreeExecute.EntryFor(Account));

        Assert.Equal([$"AccessAllowed|ObjectInherit, ContainerInherit|0x1F01FF|{_folder.User}"], Stored.Aces(dir));
    }

    [Fact]
    public void Revoke_EntryIsTheGrant_OnlyThatEntryGoes()
    {
        var dir = _folder.Tree("d");
        Stored.Write(dir, $"D:P(A;OICI;FA;;;{_folder.User})(A;OINP;FR;;;{Account})(D;;DC;;;{Account})(A;OICI;0x1200a9;;;{Account})(A;;FR;;;BG)");
        var before = Stored.Aces(dir);

        _acl.Revoke(dir, GrantSpec.Files.EntryFor(Account));

        Assert.Equal([before[0], before[2], before[3], before[4]], Stored.Aces(dir));
    }

    // the uninstall's removal of the account's grants
    [Fact]
    public async Task RemoveAll_SidHasDenyAndAllows_LeavesWhatIcaclsRemoveGLeaves()
    {
        var (ours, twin) = (_folder.Tree("1"), _folder.Tree("2"));
        foreach (var dir in (string[])[ours, twin])
            Stored.Write(dir, $"D:P(D;;DC;;;{Account})(A;;FR;;;{Account})(A;OICI;0x1301bf;;;{Account})(A;OICI;FA;;;{_folder.User})");

        _acl.RemoveAll(ours, Account);
        await Icacls.RunAsync(_folder, twin, "/remove:g", $"*{Account}");

        Assert.Equal(Stored.Tree(twin), Stored.Tree(ours));
        Assert.Equal(2, Stored.Aces(ours).Count);
    }

    private static GrantSpec Spec(string text)
    {
        return GrantSpec.Find(text) ?? throw new ArgumentException($"{text} is no spec", nameof(text));
    }

    /// <summary>
    ///     The same entries in the tree; where a new entry stands among the allow entries is the adapter's own choice: icacls puts
    ///     it before them, the adapter after, so entries granted back one by one keep their recorded order.
    /// </summary>
    private static void AssertSameEntries(string expected, string actual)
    {
        foreach (var name in (string[])["", "a.txt", "sub", @"sub\b.txt"])
            Assert.Equal(Stored.Aces(Path.Join(expected, name)).Order(StringComparer.Ordinal),
                Stored.Aces(Path.Join(actual, name)).Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    private static void RemoveAccessRule(string dir, FileSystemRights rights)
    {
        var info = new DirectoryInfo(dir);
        var security = info.GetAccessControl();
        _ = security.RemoveAccessRule(new FileSystemAccessRule(new SecurityIdentifier(Account), rights,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        info.SetAccessControl(security);
    }
}
