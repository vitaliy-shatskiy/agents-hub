using System.Runtime.Versioning;
using System.Security.AccessControl;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>The two raw writes of a recorded list: propagated with its protection flag, and on the entry alone as stored.</summary>
[SupportedOSPlatform("windows")]
[Trait("Category", "Integration")] // real access lists on disk
public sealed class DescriptorWriteTests : IDisposable
{
    private const string Account = AclFolder.BackupOperators;
    private readonly WindowsAccessControl _acl = new();
    private readonly AclFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    // PROTECTED_DACL_SECURITY_INFORMATION, the entries in the order given, the children follow
    [Fact]
    public void WritePropagated_ProtectedList_StoredInOrderAndChildrenFollow()
    {
        var dir = _folder.Tree("d");

        _acl.WritePropagated(dir, $"D:P(A;OICI;FA;;;{_folder.User})(A;OICI;FR;;;{Account})(D;;DC;;;BG)(A;;FR;;;SY)");

        Assert.True(Stored.IsProtected(dir));
        Assert.Equal(
        [
            $"AccessAllowed|ObjectInherit, ContainerInherit|0x1F01FF|{_folder.User}",
            $"AccessAllowed|ObjectInherit, ContainerInherit|0x120089|{Account}",
            $"AccessDenied|None|0x2|{AclFolder.Guests}",
            "AccessAllowed|None|0x120089|S-1-5-18",
        ], Stored.Aces(dir));
        Assert.Equal([$"AccessAllowed|Inherited|0x1F01FF|{_folder.User}", $"AccessAllowed|Inherited|0x120089|{Account}"],
            Stored.Aces(Path.Join(dir, "sub", "b.txt")));
    }

    // UNPROTECTED_DACL_SECURITY_INFORMATION, the record of an inheriting directory put back
    [Fact]
    public void WritePropagated_RecordedInheritingList_TreeAsBeforeTheProtectedOne()
    {
        var dir = _folder.Tree("d");
        _acl.Grant(dir, Grants.GrantSpec.Tree.EntryFor(Account));
        var (record, before) = (_acl.Read(dir)!.Sddl, Stored.Tree(dir));
        _acl.WritePropagated(dir, $"D:P(A;OICI;FA;;;{_folder.User})");
        Assert.NotEqual(before, Stored.Tree(dir));

        _acl.WritePropagated(dir, record);

        Assert.Equal(before, Stored.Tree(dir));
        Assert.False(Stored.IsProtected(dir));
    }

    // the entry alone, as recorded: order, inherited entries and the P and AI flags
    [Theory]
    [InlineData("D:AI(A;ID;FR;;;BO)(A;ID;FA;;;USER)(D;;DC;;;BG)(A;ID;FA;;;SY)")]
    [InlineData("D:P(A;OICI;FA;;;USER)(A;OICI;FR;;;BO)(D;;DC;;;BG)")]
    [InlineData("D:PAI(A;OICI;FA;;;USER)(A;OICI;FR;;;BO)")]
    public void WriteEntry_RecordedList_StoredAsRecordedNothingPropagated(string template)
    {
        var dir = _folder.Tree("d");
        var below = Stored.Tree(dir).Skip(1).ToList();
        var access = template.Replace("USER", _folder.User.Value, StringComparison.Ordinal);

        _acl.WriteEntry(dir, access);

        Assert.Equal(access, new RawSecurityDescriptor(Stored.Sddl(dir)).GetSddlForm(AccessControlSections.Access));
        Assert.Equal(below, Stored.Tree(dir).Skip(1), StringComparer.Ordinal);
    }

    // what the port's read records is what the write puts back
    [Fact]
    public void WriteEntry_ListReadByThePort_BackAsItWas()
    {
        var file = _folder.File("a.txt");
        Stored.Write(file, $"D:P(A;;FA;;;{_folder.User})(A;;FR;;;{Account})(D;;DC;;;BG)");
        var before = Stored.Sddl(file);
        var record = _acl.Read(file)!.Sddl;
        Assert.Equal(before, record);
        _acl.Reset(file);

        _acl.WriteEntry(file, record);

        Assert.Equal(before, Stored.Sddl(file));
    }
}
