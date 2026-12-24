using System.ComponentModel;
using System.Runtime.Versioning;
using System.Security.Principal;
using AgentsHub.Install.FirstInstall;
using AgentsHub.Install.Flip;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>Every access call reaches the entry itself: a junction's target is never read or written, a long path works.</summary>
[SupportedOSPlatform("windows")]
[Trait("Category", "Integration")] // junctions and icacls.exe
public sealed class EntryItselfTests : IDisposable
{
    private const string Account = AclFolder.BackupOperators;

    private static readonly Dictionary<string, Action<WindowsAccessControl, string, string>> Writes = new(StringComparer.Ordinal)
    {
        ["Grant"] = (acl, path, _) => acl.Grant(path, GrantSpec.TreeModify.EntryFor(Account)),
        ["GrantReplacing"] = (acl, path, _) => acl.GrantReplacing(path, GrantSpec.TreeModify.EntryFor(Account)),
        ["Revoke"] = (acl, path, _) => acl.Revoke(path, GrantSpec.TreeModify.EntryFor(AclFolder.PrintOperators)),
        ["RemoveAll"] = (acl, path, _) => acl.RemoveAll(path, AclFolder.PrintOperators),
        ["Protect"] = (acl, path, user) => acl.Protect(path, [WellKnown.Tree(user, WellKnown.FullMask)]),
        ["Reset"] = (acl, path, _) => acl.Reset(path),
        ["WritePropagated"] = (acl, path, user) => acl.WritePropagated(path, $"D:P(A;OICI;FA;;;{user})(A;OICI;FR;;;{Account})"),
        ["WriteEntry"] = (acl, path, user) => acl.WriteEntry(path, $"D:P(A;OICI;FA;;;{user})(A;OICI;FR;;;{Account})"),
        ["ResetBelow"] = (acl, path, _) => acl.ResetBelow(path),
    };

    private readonly WindowsAccessControl _acl = new();
    private readonly AclFolder _folder = new();
    private readonly AclFolder _elsewhere = new();

    public void Dispose()
    {
        _folder.Dispose();
        _elsewhere.Dispose();
    }

    // a propagating write or a tree walk that meets a junction
    [Theory]
    [InlineData("Grant")]
    [InlineData("GrantReplacing")]
    [InlineData("Revoke")]
    [InlineData("RemoveAll")]
    [InlineData("Protect")]
    [InlineData("Reset")]
    [InlineData("WritePropagated")]
    [InlineData("ResetBelow")]
    public void Write_JunctionInTheTree_TargetUntouched(string write)
    {
        var (dir, target) = (_folder.Tree("d"), _elsewhere.Tree("target"));
        _ = _folder.Junction(@"d\link", target);
        Prepare(dir);
        // own entries a reset that followed the link would drop
        foreach (var path in (string[])[target, Path.Join(target, "a.txt"), Path.Join(target, "sub")])
            _acl.Grant(path, new AccessEntry(AclFolder.Guests, AceKind.Allow, GrantSpec.ReadMask, AceInheritance.None));
        var (before, tree) = (Stored.Tree(target), Stored.Tree(dir));

        Writes[write](_acl, dir, _folder.User.Value);

        Assert.Equal(before, Stored.Tree(target));
        Assert.NotEqual(tree, Stored.Tree(dir));
    }

    // the call names the junction itself
    [Theory]
    [InlineData("Grant")]
    [InlineData("GrantReplacing")]
    [InlineData("Revoke")]
    [InlineData("RemoveAll")]
    [InlineData("Protect")]
    [InlineData("Reset")]
    [InlineData("WritePropagated")]
    [InlineData("WriteEntry")]
    public void Write_PathIsAJunction_LinkWrittenTargetUntouched(string write)
    {
        var target = _elsewhere.Tree("target");
        var link = _folder.Junction("link", target);
        Prepare(link);
        var (before, own) = (Stored.Tree(target), _acl.Read(link)!.Sddl);

        Writes[write](_acl, link, _folder.User.Value);

        Assert.Equal(before, Stored.Tree(target));
        Assert.NotEqual(own, _acl.Read(link)!.Sddl, StringComparer.Ordinal);
    }

    // icacls /L marks the link, icacls without it the target
    [Fact]
    public async Task Read_Junction_ItsOwnDescriptorNotTheTargets()
    {
        var target = _elsewhere.Dir("target");
        var link = _folder.Junction("link", target);
        await Icacls.RunAsync(_folder, link, "/grant", $"*{Account}:R", "/L");
        await Icacls.RunAsync(_elsewhere, target, "/grant", $"*{AclFolder.Guests}:R");

        var read = _acl.Read(link)!;

        Assert.Contains(read.Dacl!, e => string.Equals(e.Sid, Account, StringComparison.Ordinal));
        Assert.DoesNotContain(read.Dacl!, e => string.Equals(e.Sid, AclFolder.Guests, StringComparison.Ordinal));
    }

    // a link is a row of its own, never entered; a directory that cannot be listed is a row with the error
    [Fact]
    public void Walk_JunctionAndLockedDirectory_ARowEachNothingFollowedOrSkipped()
    {
        var dir = _folder.Tree("d");
        var link = _folder.Junction(@"d\link", _elsewhere.Tree("target"));
        var locked = Path.Join(dir, "sub");
        _acl.Grant(locked, new AccessEntry(_folder.User.Value, AceKind.Deny, 0x1, AceInheritance.None));

        var rows = FlipTree.Walk(InstallMachineFactory.Create(), dir).ToList();

        Assert.Equal([dir, Path.Join(dir, "a.txt"), link, locked, locked], rows.Select(r => r.Path).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(locked, Assert.Single(rows, r => r.Error is not null).Path);
    }
    [Fact]
    public void Read_NoSuchEntry_Null()
    {
        Assert.Null(_acl.Read(_folder.Under("none")));
        Assert.Null(_acl.Read(_folder.Under(@"none\below")));
    }

    // the calls work in the \\?\ form and past MAX_PATH; where the form starts: EntryHandleTests
    [Theory]
    [InlineData("Grant", 240)]
    [InlineData("Grant", 300)]
    [InlineData("GrantReplacing", 300)]
    [InlineData("Revoke", 300)]
    [InlineData("RemoveAll", 300)]
    [InlineData("Protect", 300)]
    [InlineData("Reset", 300)]
    [InlineData("ResetBelow", 300)]
    [InlineData("WriteEntry", 300)]
    [InlineData("WritePropagated", 300)]
    public void Write_LongPath_WrittenAsOnAShortOne(string write, int length)
    {
        var (dir, twin) = (_folder.Tree(Deep(length)), _folder.Tree("short"));
        Assert.True(dir.Length >= length);
        foreach (var path in (string[])[dir, twin])
        {
            Prepare(path);
            _acl.Grant(Path.Join(path, "a.txt"), GrantSpec.File.EntryFor(AclFolder.Guests));
        }

        var before = Stored.Tree(dir);
        Writes[write](_acl, dir, _folder.User.Value);
        Writes[write](_acl, twin, _folder.User.Value);

        Assert.Equal(Stored.Tree(twin), Stored.Tree(dir));
        Assert.NotEqual(before, Stored.Tree(dir));
        Assert.Equal(Stored.Sddl(dir), _acl.Read(dir)!.Sddl);
    }

    // without administrator rights the user is the one owner a test may set
    [Fact]
    public void SetOwner_CurrentUser_OwnerSetAnotherSidRefused()
    {
        SkipWhenElevated();
        var (dir, target) = (_folder.Tree("d"), _elsewhere.Tree("target"));
        _ = _folder.Junction(@"d\link", target);
        var before = Stored.Tree(dir);

        _acl.SetOwnerTree(dir, _folder.User.Value);
        _acl.SetOwner(Path.Join(dir, "a.txt"), _folder.User.Value);

        Assert.Equal(_folder.User.Value, Stored.OwnerSid(Path.Join(dir, "sub", "b.txt")));
        Assert.Equal(before, Stored.Tree(dir));
        // the call reaches Windows with the SID it is given: ERROR_INVALID_OWNER for one this user may not assign
        Assert.Equal(1307, Assert.Throws<Win32Exception>(() => _acl.SetOwner(dir, WellKnownSids.LocalSystem)).NativeErrorCode);
    }

    /// <summary>An own entry for the revoke and the removal to take, and for the reset to drop.</summary>
    private void Prepare(string path)
    {
        _acl.Grant(path, GrantSpec.TreeModify.EntryFor(AclFolder.PrintOperators));
        if (File.Exists(Path.Join(path, "a.txt")) && !new DirectoryInfo(path).Attributes.HasFlag(FileAttributes.ReparsePoint))
            _acl.Grant(Path.Join(path, "a.txt"), GrantSpec.File.EntryFor(AclFolder.PrintOperators));
    }

    /// <summary>A relative path that makes the full one at least <paramref name="length" /> characters long.</summary>
    private string Deep(int length)
    {
        var relative = "deep";
        while (_folder.Under(relative).Length < length)
            relative = Path.Join(relative, new string('x', Math.Clamp(length - _folder.Under(relative).Length - 1, 1, 60)));
        return relative;
    }

    /// <summary>An owner write turns on restore, backup and take-ownership where the token holds them: a test never does that.</summary>
    private static void SkipWhenElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        Assert.SkipWhen(new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator),
            "elevated: an owner write would enable privileges for the whole test process; run without administrator rights");
    }
}
