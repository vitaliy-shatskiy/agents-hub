using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>The recursive delete on disk: links go as links, read-only entries go too, what cannot be listed is all that stays.</summary>
[SupportedOSPlatform("windows")]
[Trait("Category", "Integration")] // real junctions
public sealed class WindowsFilesTests : IDisposable
{
    private readonly AclFolder _elsewhere = new();
    private readonly WindowsFiles _files = new();
    private readonly AclFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
        _elsewhere.Dispose();
    }

    [Fact]
    public void DeleteTree_SubfolderCannotBeListed_OnlyThatSubfolderLeft()
    {
        var (dir, target) = (_folder.Tree("d"), _elsewhere.Tree("target"));
        _ = _folder.Junction(@"d\link", target);
        _ = _folder.Dir(@"d\z");
        _ = _folder.File(@"d\z\last.txt");
        var locked = Path.Join(dir, "sub");
        new WindowsAccessControl().Grant(locked, new AccessEntry(_folder.User.Value, AceKind.Deny, 0x1, AceInheritance.None));

        _ = Assert.Throws<UnauthorizedAccessException>(() => _files.DeleteTree(dir));

        Assert.Equal([locked], Directory.GetFileSystemEntries(dir));
        Assert.True(File.Exists(Path.Join(locked, "b.txt")));
        Assert.True(File.Exists(Path.Join(target, "sub", "b.txt")));
    }

    [Fact]
    public void DeleteTree_ReadOnlyFileDirectoryAndJunction_TreeGoneTargetKept()
    {
        var (dir, target) = (_folder.Tree("d"), _elsewhere.Tree("target"));
        var link = _folder.Junction(@"d\link", target);
        File.SetAttributes(target, FileAttributes.Directory | FileAttributes.ReadOnly);
        foreach (var path in (string[])[Path.Join(dir, "sub", "b.txt"), Path.Join(dir, "sub"), link])
            File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);

        _files.DeleteTree(dir);

        Assert.False(Directory.Exists(dir));
        Assert.True(File.Exists(Path.Join(target, "sub", "b.txt")));
        Assert.True(File.GetAttributes(target).HasFlag(FileAttributes.ReadOnly));
    }

    // pnpm links the files of node_modules to its store: one file, one set of attributes, two names
    [Fact]
    public void DeleteTree_ReadOnlyHardLinkOfAFileOutside_OutsideNameKeepsItsAttributes()
    {
        var (dir, outside) = (_folder.Dir("d"), _elsewhere.File("store.txt"));
        File.SetAttributes(outside, FileAttributes.ReadOnly);
        if (!CreateHardLink(Path.Join(dir, "linked.txt"), outside, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "CreateHardLinkW");

        _files.DeleteTree(dir);

        Assert.False(Directory.Exists(dir));
        Assert.True(File.GetAttributes(outside).HasFlag(FileAttributes.ReadOnly));
    }

    [Fact]
    public void DeleteTree_PathIsAJunction_LinkGoneTargetKept()
    {
        var target = _elsewhere.Tree("target");
        var readOnly = Path.Join(target, "sub", "b.txt");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly); // what a pass that entered the link would delete first
        var link = _folder.Junction("link", target);

        _files.DeleteTree(link);

        Assert.False(Directory.Exists(link));
        Assert.True(File.Exists(readOnly));
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string name, string existing, IntPtr security);
}
