using System.Runtime.Versioning;
using AgentsHub.Install.Flip;
using AgentsHub.Install.Grants;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>A grant on an inheriting entry keeps the stored list canonical: the own entries before the inherited ones.</summary>
[SupportedOSPlatform("windows")]
[Trait("Category", "Integration")] // real access lists on disk
public sealed class CanonicalOrderTests : IDisposable
{
    private const string Account = AclFolder.BackupOperators;

    private static readonly Dictionary<string, Action<WindowsAccessControl, string>> Grants = new(StringComparer.Ordinal)
    {
        ["Grant"] = (acl, path) => acl.Grant(path, GrantSpec.TreeModify.EntryFor(Account)),
        ["GrantReplacing"] = (acl, path) => acl.GrantReplacing(path, GrantSpec.TreeModify.EntryFor(Account)),
        ["Flip"] = Flip,
    };

    private readonly WindowsAccessControl _acl = new();
    private readonly AclFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Theory]
    [InlineData("Grant")]
    [InlineData("GrantReplacing")]
    [InlineData("Flip")]
    public void Grant_ChildWithInheritedEntries_ListStaysCanonical(string grant)
    {
        var child = _folder.Dir(@"parent\child");
        _acl.Grant(child, GrantSpec.Tree.EntryFor(AclFolder.Guests));

        Grants[grant](_acl, child);

        var aces = Stored.Aces(child);
        Assert.Equal(
        [
            $"AccessAllowed|ObjectInherit, ContainerInherit|0x120089|{AclFolder.Guests}",
            $"AccessAllowed|ObjectInherit, ContainerInherit|0x1301BF|{Account}",
        ], aces.Take(2), StringComparer.Ordinal);
        Assert.Equal(2, aces.Skip(2).Count(a => a.Contains("Inherited", StringComparison.Ordinal)));
        Assert.True(IsCanonical(child));
    }

    // the check above can fail: an own entry stored after an inherited one
    [Fact]
    public void IsCanonical_OwnEntryAfterInherited_False()
    {
        var dir = _folder.Dir("d");
        Stored.Write(dir, $"D:AI(A;OICIID;FA;;;{_folder.User})(A;OICI;FR;;;{Account})");

        Assert.False(IsCanonical(dir));
    }

    /// <summary>The flip grant: Modify merged into the list as read, written propagated.</summary>
    private static void Flip(WindowsAccessControl acl, string path)
    {
        var access = FlipSddl.Parse(FlipSddl.AccessPart(acl.Read(path)?.Sddl)) ?? throw new InvalidOperationException($"{path}: no access list read");
        acl.WritePropagated(path, FlipSddl.WithModify(access, Account));
    }

    private static bool IsCanonical(string dir)
    {
        return new DirectoryInfo(dir).GetAccessControl().AreAccessRulesCanonical;
    }
}
