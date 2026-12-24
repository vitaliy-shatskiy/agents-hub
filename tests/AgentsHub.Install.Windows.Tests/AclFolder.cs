using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using AgentsHub.TestSupport;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>
///     The temporary folder one test owns: full control for the current user and SYSTEM, nothing inherited. Every path comes
///     from <see cref="Under" />, which refuses one outside. Disposing deletes the junctions first, as links, then gives
///     the user the rest back (a test may have locked it) and deletes it.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class AclFolder : IDisposable
{
    /// <summary>Built-in groups the test user is no member of; icacls takes only a SID that has a name.</summary>
    public const string Guests = "S-1-5-32-546", BackupOperators = "S-1-5-32-551", PrintOperators = "S-1-5-32-550";

    public AclFolder()
    {
        using var identity = WindowsIdentity.GetCurrent();
        User = identity.User ?? throw new InvalidOperationException("the current user has no SID");
        Root = Directory.CreateTempSubdirectory("aghub-acl-").FullName;
        new DirectoryInfo(Root).SetAccessControl(Open(User));
    }

    public string Root { get; }

    public SecurityIdentifier User { get; }

    public void Dispose()
    {
        DeleteLinks(new DirectoryInfo(Root));
        GiveBack(new DirectoryInfo(Root));
        TempDirs.DeleteTree(Root);
    }

    /// <summary>The full path of <paramref name="relative" />, asserted to lie in this folder.</summary>
    public string Under(string relative)
    {
        var path = Path.GetFullPath(Path.Join(Root, relative));
        Assert.StartsWith(Root + Path.DirectorySeparatorChar, path, StringComparison.OrdinalIgnoreCase);
        return path;
    }

    public string Dir(string relative)
    {
        return Directory.CreateDirectory(Under(relative)).FullName;
    }

    public string File(string relative)
    {
        var path = Under(relative);
        System.IO.File.WriteAllText(path, "x");
        return path;
    }

    /// <summary>A directory holding a file and a subdirectory with a file: what a propagating write reaches.</summary>
    public string Tree(string relative)
    {
        var dir = Dir(relative);
        _ = File(Path.Join(relative, "a.txt"));
        _ = Dir(Path.Join(relative, "sub"));
        _ = File(Path.Join(relative, "sub", "b.txt"));
        return dir;
    }

    /// <summary>A junction made by the adapter.</summary>
    public string Junction(string relative, string target)
    {
        var link = Under(relative);
        new WindowsLinks().CreateJunction(link, target);
        return link;
    }

    /// <summary>Deletes each junction below as a link, never entering it; one in a locked directory shows once that is given back.</summary>
    private static void DeleteLinks(DirectoryInfo directory)
    {
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.None, IgnoreInaccessible = true };
        foreach (var child in directory.GetDirectories("*", options))
            if (child.LinkTarget is null)
                DeleteLinks(child);
            else
                child.Delete();
    }

    /// <summary>The owner may always rewrite a list.</summary>
    private void GiveBack(DirectoryInfo directory)
    {
        directory.SetAccessControl(Open(User));
        DeleteLinks(directory);
        foreach (var child in directory.EnumerateFileSystemInfos())
            if (child is DirectoryInfo sub)
                GiveBack(sub);
            else
                ((FileInfo)child).SetAccessControl(OpenFile(User));
    }

    private static DirectorySecurity Open(SecurityIdentifier user)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        foreach (var sid in (SecurityIdentifier[])[user, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)])
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None,
                AccessControlType.Allow));
        return security;
    }

    private static FileSecurity OpenFile(SecurityIdentifier user)
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
        return security;
    }
}
