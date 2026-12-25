using AgentsHub.Cli.Verbs;
using AgentsHub.Paths;
using AgentsHub.TestSupport;

namespace AgentsHub.Cli.Tests;

/// <summary>What <see cref="GitRepoFiles" /> decides before it starts git, and which git it would start.</summary>
public sealed class GitRepoFilesNoGitTests : IDisposable
{
    private readonly string _tmp = Directory.CreateTempSubdirectory("aghub-gitfiles-").FullName;

    public void Dispose()
    {
        TempDirs.DeleteTree(_tmp);
    }

    /// <summary>A folder with no <c>.git</c> of its own is not listed, inside a work tree or outside any.</summary>
    [Fact]
    public void List_FolderThatIsNoWorkTreesTop_Null()
    {
        var sub = Directory.CreateDirectory(Path.Combine(_tmp, "repo", "sub")).FullName;
        Directory.CreateDirectory(Path.Combine(_tmp, "repo", ".git"));
        var plain = Directory.CreateDirectory(Path.Combine(_tmp, "plain")).FullName;
        File.WriteAllText(Path.Combine(plain, "a.ps1"), "# a\n");
        var git = new GitRepoFiles(Path.Combine(_tmp, "no-git.exe")); // starting it would throw

        Assert.Null(git.List(sub));
        Assert.Null(git.List(plain));
    }

    [Fact]
    public void List_GitMissing_Throws()
    {
        Directory.CreateDirectory(Path.Combine(_tmp, ".git"));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            new GitRepoFiles(Path.Combine(_tmp, "no-git.exe")).List(_tmp));

        Assert.Contains("no-git.exe", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OnPath_RelativeEntrySkipped_FullPathFolderFound()
    {
        // a relative folder that does hold a git.exe from the current folder (the temp folder may be on another drive: no relative path)
        var relative = "aghub-planted-" + Guid.NewGuid().ToString("N");
        var planted = Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, relative)).FullName;
        try
        {
            var real = Directory.CreateDirectory(Path.Combine(_tmp, "real")).FullName;
            var exe = OperatingSystem.IsWindows() ? "git.exe" : "git";
            File.WriteAllText(Path.Combine(planted, exe), "");
            File.WriteAllText(Path.Combine(real, exe), "");
            Assert.True(File.Exists(Path.Combine(relative, exe)));

            var found = ExecutablePaths.OnPath("git", string.Join(Path.PathSeparator, ".", relative, "", real));

            Assert.Equal(Path.Combine(real, exe), found);
            Assert.Null(ExecutablePaths.OnPath("git", relative));
        }
        finally
        {
            TempDirs.DeleteTree(planted);
        }
    }
}
