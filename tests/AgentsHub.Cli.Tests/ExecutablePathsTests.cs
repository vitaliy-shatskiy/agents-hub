using AgentsHub.Paths;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

public sealed class ExecutablePathsTests : IDisposable
{
    private readonly string _tmp = Directory.CreateTempSubdirectory("aghub-onpath-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_tmp);
    }

    private string Folder(string name, params string[] files)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_tmp, name)).FullName;
        foreach (var f in files)
            File.WriteAllText(Path.Combine(dir, f), "");
        return dir;
    }

    [Fact]
    public void OnPath_CmdShimWithPathExt_Found()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "PATHEXT is Windows-only");
        var dir = Folder("bin", "hk.cmd");

        Assert.Equal(Path.Combine(dir, "hk.cmd"), ExecutablePaths.OnPath("hk", dir, ".COM;.EXE;.BAT;.CMD"), ignoreCase: true);
    }

    [Fact]
    public void OnPath_PathExtOrder_EarlierExtensionWinsInOneFolder()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "PATHEXT is Windows-only");
        var dir = Folder("bin", "pnpm.CMD", "pnpm.EXE");

        Assert.Equal(Path.Combine(dir, "pnpm.EXE"), ExecutablePaths.OnPath("pnpm", dir, ".EXE;.CMD"), ignoreCase: true);
    }

    [Fact]
    public void OnPath_FolderOrder_EarlierFolderWinsOverExtensionOrder()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "PATHEXT is Windows-only");
        var first = Folder("first", "tool.cmd");
        var second = Folder("second", "tool.exe");

        Assert.Equal(Path.Combine(first, "tool.cmd"),
            ExecutablePaths.OnPath("tool", string.Join(Path.PathSeparator, first, second), ".EXE;.CMD"), ignoreCase: true);
    }

    [Fact]
    public void OnPath_RelativeEntryWithPathExt_Skipped()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "PATHEXT is Windows-only");
        var relative = "aghub-planted-" + Guid.NewGuid().ToString("N");
        var planted = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, relative)).FullName;
        try
        {
            File.WriteAllText(Path.Combine(planted, "hk.cmd"), "");

            Assert.Null(ExecutablePaths.OnPath("hk", string.Join(Path.PathSeparator, ".", relative, ""), ".CMD"));
        }
        finally
        {
            TempDirs.DeleteTree(planted);
        }
    }

    [Fact]
    public void OnPath_NameWithExtension_TriedAsIs()
    {
        var dir = Folder("bin", "gitleaks.exe");

        Assert.Equal(Path.Combine(dir, "gitleaks.exe"), ExecutablePaths.OnPath("gitleaks.exe", dir, ".CMD"));
    }

    [Fact]
    public void OnPath_TwoArgumentForm_StillExeOnly()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "PATHEXT is Windows-only");
        var dir = Folder("bin", "hk.cmd");

        Assert.Null(ExecutablePaths.OnPath("hk", dir));
    }
}
