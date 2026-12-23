using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AgentsHub.Install.Machine;
using AgentsHub.TestSupport;

namespace AgentsHub.Install.Windows.Tests;

/// <summary>
///     The delete of a tree that holds loaded files, on disk: this process's own files wait beside the tree for the
///     restart, another program's stay and are named. What would be scheduled is recorded: this PC's list is never written.
/// </summary>
[SupportedOSPlatform("windows")]
[Trait("Category", "Integration")] // real junctions, loaded images and a spawned program
public sealed class WindowsTreeRemovalTests : IDisposable
{
    private const AceInheritance Both = AceInheritance.ObjectInherit | AceInheritance.ContainerInherit;

    private static readonly string System32 = Environment.GetFolderPath(Environment.SpecialFolder.System);

    private readonly AclFolder _elsewhere = new();
    private readonly AclFolder _folder = new();
    private readonly List<IntPtr> _loaded = [];
    private readonly List<string> _scheduled = [];

    public void Dispose()
    {
        _loaded.ForEach(NativeLibrary.Free);
        _folder.Dispose();
        _elsewhere.Dispose();
    }

    [Fact]
    public void Remove_NothingInUse_TreeGoneNothingScheduled()
    {
        var tree = _folder.Tree("hub");

        var removal = Removal().Remove(tree);

        Assert.Null(removal.Aside);
        Assert.Empty(removal.Left);
        Assert.False(Directory.Exists(tree));
        Assert.Empty(_scheduled);
    }

    [Fact]
    public void Remove_OwnLoadedFiles_TreeGoneAndOnlyPathsBesideItScheduled()
    {
        var target = _elsewhere.Tree("target");
        var tree = _folder.Tree("hub");
        _ = _folder.Junction(@"hub\current", target);
        var first = Load(Path.Join("hub", "bin", "v1", "same.dll"));
        // longer than 260 characters, and the first one's name again
        var second = Load(Path.Join("hub", "bin", new string('p', 150), new string('q', 100), "same.dll"));
        File.SetAttributes(first, FileAttributes.ReadOnly);
        // the control: Windows refuses to delete them
        _ = Assert.ThrowsAny<Exception>(() => new WindowsFiles().DeleteTree(tree));

        var removal = Removal().Remove(tree);

        Assert.True(removal.Left.Count == 0, string.Join(" | ", removal.Left));
        Assert.False(Directory.Exists(tree));
        Assert.All((string[])[first, second], p => Assert.False(File.Exists(p)));
        Assert.True(File.Exists(Path.Join(target, "sub", "b.txt")));
        var aside = Assert.IsType<string>(removal.Aside);
        Assert.StartsWith(tree + ".removed-", aside, StringComparison.Ordinal);
        var waiting = Directory.GetFiles(aside);
        Assert.Equal(2, waiting.Length);
        // a plain delete refuses a read-only file, and the restart's may be one
        Assert.All(waiting, p => Assert.False(File.GetAttributes(p).HasFlag(FileAttributes.ReadOnly)));
        // nothing below the tree's path, where a later install puts its files; the directory last, once it is empty
        Assert.Equal(waiting.Order(StringComparer.Ordinal), _scheduled.SkipLast(1).Order(StringComparer.Ordinal));
        Assert.Equal(aside, _scheduled[^1]);
    }

    [Fact]
    public void Remove_OwnLoadedFile_WaitsUnderTheTreesAccessList()
    {
        var tree = _folder.Dir("hub");
        var acl = new WindowsAccessControl();
        acl.Protect(tree, [new AccessEntry(_folder.User.Value, AceKind.Allow, 0x1F01FF, Both)]);
        var closed = acl.Read(tree);
        _ = Load(Path.Join("hub", "own.dll"));

        var removal = Removal().Remove(tree);

        var aside = acl.Read(Assert.IsType<string>(removal.Aside));
        Assert.True(aside?.Protected);
        Assert.Equal(closed?.Dacl, aside?.Dacl);
    }

    [Fact]
    public void Remove_FileOfAnotherProgram_StaysNamedAndIsNotScheduled()
    {
        var tree = _folder.Tree("hub");
        var own = Load(Path.Join("hub", "own.dll"));
        var program = Path.Join(tree, "sub", "waiter.exe");
        File.Copy(Path.Join(System32, "ping.exe"), program);
        using var other = Process.Start(new ProcessStartInfo(program, ["-n", "60", "127.0.0.1"])
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }) ?? throw new InvalidOperationException("no process");
        try
        {
            var removal = Removal().Remove(tree);

            var left = Assert.Single(removal.Left);
            Assert.StartsWith($"{program} (in use by ", left, StringComparison.Ordinal);
            Assert.EndsWith($", process {other.Id})", left, StringComparison.Ordinal);
            Assert.Equal([program], Directory.GetFiles(tree, "*", SearchOption.AllDirectories));
            Assert.False(File.Exists(own));
            Assert.Equal(2, _scheduled.Count); // the own file and its directory
        }
        finally
        {
            other.Kill();
            other.WaitForExit();
        }
    }

    [Fact]
    public void Remove_RestartDeleteRefused_NamesTheMovedFileAndItsDirectory()
    {
        var tree = _folder.Dir("hub");
        var own = Load(Path.Join("hub", "own.dll"));

        var removal = new WindowsTreeRemoval(new WindowsFiles(), p => throw new Win32Exception(5, $"{p} is not scheduled")).Remove(tree);

        Assert.False(Directory.Exists(tree));
        Assert.False(File.Exists(own));
        // the tree is gone, so a retry would find nothing: said apart from what stays in the tree
        Assert.Empty(removal.Left);
        Assert.StartsWith($@"{removal.Aside}\", removal.Unscheduled, StringComparison.Ordinal);
        Assert.EndsWith("-own.dll is not scheduled", removal.Unscheduled, StringComparison.Ordinal);
    }

    [Fact]
    public void Remove_JunctionThatCannotBeDeleted_NotEntered()
    {
        var target = _elsewhere.Tree("target");
        var tree = _folder.Tree("hub");
        var link = _folder.Junction(@"hub\link", target);
        // open without FILE_SHARE_DELETE: Windows refuses the delete of the link
        using var held = NativeFiles.CreateFile(link, NativeFiles.Delete, (uint)FileShare.ReadWrite, IntPtr.Zero,
            NativeFiles.OpenExisting, NativeFiles.BackupSemantics | NativeFiles.OpenReparsePoint, IntPtr.Zero);
        Assert.False(held.IsInvalid);

        var removal = Removal().Remove(tree);

        Assert.StartsWith($"{tree} (", Assert.Single(removal.Left), StringComparison.Ordinal);
        Assert.True(Directory.Exists(link));
        Assert.True(File.Exists(Path.Join(target, "a.txt")));
        Assert.True(File.Exists(Path.Join(target, "sub", "b.txt")));
        Assert.Null(removal.Aside);
        Assert.Empty(_scheduled);
    }

    /// <summary>
    ///     A list written after the create raises a security change, and until then any user may enter; the control directory
    ///     shows that the watcher sees one.
    /// </summary>
    [Fact]
    public async Task Remove_OwnLoadedFile_DirectoryBesideMadeWithItsListInOneCall()
    {
        var tree = _folder.Dir("hub");
        var acl = new WindowsAccessControl();
        _ = Load(Path.Join("hub", "own.dll"));
        var control = _folder.Under("control");
        ConcurrentQueue<string> changed = [];
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new FileSystemWatcher(_folder.Root);
        watcher.NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.Security;
        watcher.Changed += (_, e) =>
        {
            changed.Enqueue(e.FullPath);
            if (string.Equals(e.FullPath, control, StringComparison.OrdinalIgnoreCase))
                seen.TrySetResult();
        };
        watcher.EnableRaisingEvents = true;

        var removal = Removal().Remove(tree);
        acl.WriteEntry(_folder.Dir("control"), $"D:P(A;OICI;FA;;;{_folder.User.Value})");
        await seen.Task.WaitAsync(TestTimeouts.Hang, TestContext.Current.CancellationToken);

        Assert.DoesNotContain(Assert.IsType<string>(removal.Aside), changed, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void CreateDirectory_Exists_RefusedAndItsListKept()
    {
        var made = _folder.Dir("made");
        var acl = new WindowsAccessControl();
        var before = acl.Read(made)?.Sddl;

        _ = Assert.Throws<Win32Exception>(() => WindowsAccessControl.CreateDirectory(made, $"D:P(A;OICI;FA;;;{_folder.User.Value})"));

        Assert.Equal(before, acl.Read(made)?.Sddl);
    }

    private WindowsTreeRemoval Removal()
    {
        return new WindowsTreeRemoval(new WindowsFiles(), _scheduled.Add);
    }

    /// <summary>A copy of a system library, loaded into this process.</summary>
    private string Load(string relative)
    {
        var path = _folder.Under(relative);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!); // a path below the folder has a parent
        File.Copy(Path.Join(System32, "version.dll"), path);
        _loaded.Add(NativeLibrary.Load(EntryHandle.LongForm(path)));
        return path;
    }
}
