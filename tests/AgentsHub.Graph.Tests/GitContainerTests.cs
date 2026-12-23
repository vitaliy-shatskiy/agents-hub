using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using AgentsHub.Graph.Indexing;
using Microsoft.Win32.SafeHandles;

namespace AgentsHub.Graph.Tests;

/// <summary>
///     git in its container: the operating system refuses every file it was not granted. Containment tests first show the
///     bytes come back outside it. Nested classes run in parallel.
/// </summary>
[SupportedOSPlatform("windows")]
public abstract partial class GitContainerTests : IDisposable
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly string? GitPath = GitOnPath.Value;

    /// <summary>Only a bound: the processes' exits are waited for.</summary>
    private static readonly TimeSpan GoneWithin = TestTimeouts.Hang;

    private readonly string _root = Directory.CreateTempSubdirectory("aghub-container-").FullName;

    /// <summary>Held open until the test ends (<see cref="Part2.TreeAsync" />).</summary>
    private List<Process> _tree = [];

    private string ScratchRoot => Path.Combine(_root, "hub-data", "git-scratch");

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
            return;
        foreach (var process in _tree)
            process.Dispose();
        TempDirs.DeleteTree(_root);
    }

    private static void Need()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("the container is Windows'");
        if (GitPath is null)
            Assert.Skip("git is not installed here");
    }

    private async Task<GitProcess> MakeAsync(TimeSpan? timeout = null)
    {
        var git = GitTestContainer.Process(GitPath, ScratchRoot, timeout);
        Assert.Null(await git.StartAsync(None));
        return git;
    }

    /// <summary>A repository with two commits on f.md; granted to the tests' container when asked.</summary>
    private string NewRepo(string name, bool granted)
    {
        var repo = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        EmptyGitRepo.CopyInto(repo); // as git init -q, without a git start
        foreach (var (subject, text) in new[]
                     { ("one", "line one\nline two\n"), ("two", "line one\nline 2 changed\n") })
        {
            File.WriteAllText(Path.Combine(repo, "f.md"), text);
            Plain(repo, "add", "--", "f.md");
            Plain(repo, "-c", "user.name=t", "-c", "user.email=t@t", "-c", "commit.gpgsign=false", "commit", "-q", "-m",
                $"{name}-{subject}");
        }

        if (granted)
            GitTestContainer.Grant(repo);
        return repo;
    }

    private static string Name(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return ""; // it ended meanwhile
        }
    }

    /// <summary>
    ///     Waits on the handles <see cref="Part2.TreeAsync" /> opened: a held handle keeps its process id from being reused.
    /// </summary>
    private static async Task AssertGoneAsync(List<Process> tree)
    {
        Assert.NotEmpty(tree);
        var exited = Task.WhenAll(tree.Select(p => p.WaitForExitAsync(TestContext.Current.CancellationToken)));
        await Task.WhenAny(exited, Task.Delay(GoneWithin, TestContext.Current.CancellationToken));
        if (exited.IsCompletedSuccessfully)
            return;
        var parents = Parents();
        Assert.Fail($"still running {GoneWithin.TotalSeconds:0} s after the stop: " + string.Join("; ",
            tree.Where(p => !p.HasExited).Select(p => parents.TryGetValue(p.Id, out var parent)
                ? Survivor(p.Id, Name(p.Id), Started(p.Id), parent, Name(parent), Started(parent))
                : Survivor(p.Id, Name(p.Id), Started(p.Id), null, null, null))));
    }

    /// <summary>A parent started after its child is another process that took the id.</summary>
    internal static string Survivor(int id, string name, DateTime? started, int? parent, string? parentName,
        DateTime? parentStarted)
    {
        static string At(DateTime? t)
        {
            return t is { } v ? "started " + v.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) : "start unknown";
        }

        var self = $"{id} {(name.Length > 0 ? name : "?")} {At(started)}";
        return (parent, parentName) switch
        {
            (null, _) => $"{self} (parent unknown)",
            (var p, null or "") => $"{self} (parent {p} ended)",
            var (p, n) => $"{self} (parent {p} {n} {At(parentStarted)})"
        };
    }

    /// <summary>Every process's parent id, from one snapshot of the system's processes.</summary>
    private static Dictionary<int, int> Parents()
    {
        var parents = new Dictionary<int, int>();
        using var snapshot = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.SnapProcess, 0);
        Assert.False(snapshot.IsInvalid);
        var entry = new NativeMethods.ProcessEntry { Size = Marshal.SizeOf<NativeMethods.ProcessEntry>() };
        for (var more = NativeMethods.Process32FirstW(snapshot, ref entry);
             more;
             more = NativeMethods.Process32NextW(snapshot, ref entry))
            parents[entry.ProcessId] = entry.ParentProcessId;
        return parents;
    }

    /// <summary>The handle is opened now; null when the process ended since the snapshot.</summary>
    private static Process? Open(int id)
    {
        Process? process = null;
        try
        {
            process = Process.GetProcessById(id);
            _ = process.SafeHandle;
            return process;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            process?.Dispose();
            return null; // no such process any more: already gone
        }
    }

    /// <summary>A process and every descendant of it, from one snapshot of the system's processes.</summary>
    private static List<int> Tree(int root)
    {
        var parents = Parents();
        var tree = new List<int> { root };
        for (var i = 0; i < tree.Count; i++)
        {
            var parentStarted = Started(tree[i]);
            tree.AddRange(parents
                .Where(p => p.Value == tree[i] && !tree.Contains(p.Key) && Started(p.Key) >= parentStarted)
                .Select(p => p.Key).ToList());
        }

        return tree;
    }

    /// <summary>
    ///     Null when it ended. Windows reuses a dead parent's id, so an older process can look like a child; a child never
    ///     starts before its parent.
    /// </summary>
    private static DateTime? Started(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return process.StartTime;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null; // it ended meanwhile, or it is not ours to read: not a child of this git
        }
    }

    /// <summary>A plain git outside any container, without the caller's <c>GIT_*</c> environment.</summary>
    private static (int Code, string Output, string Error) Plain(string dir, params string[] args)
    {
        return TestGit.Run(GitPath!, dir, args);
    }

    private static (int Code, string Output, string Error) Run(string exe, string dir, string[] args)
    {
        var start = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            WorkingDirectory = dir, CreateNoWindow = true, UseShellExecute = false
        };
        foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase))
                     .ToList())
            start.Environment.Remove(name);
        start.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar));
        foreach (var a in args)
            start.ArgumentList.Add(a);
        Process started;
        lock (ChildStarts.Gate) // it inherits every inheritable handle: never while another start's pipe end is open
            started = Process.Start(start)!;
        using var p = started;
        p.StandardInput.Close();
        var error = new StringBuilder();
        var gate = new Lock();
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
                lock (gate)
                    error.Append(e.Data).Append('\n');
        };
        p.BeginErrorReadLine();
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit(); // without a limit it also waits for the stderr reader to drain
        lock (gate)
            return (p.ExitCode, output, error.ToString());
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Part1 : GitContainerTests
    {
        private static void Junction(string path, string target)
        {
            var (code, _, error) = Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Path.GetTempPath(),
                ["/d", "/c", "mklink", "/J", path, target]);
            Assert.True(code == 0, error);
        }

        /// <summary>A blob written into <paramref name="other" /> only.</summary>
        private static (string Hash, string Text) Secret(string repo, string other)
        {
            for (var i = 0; i < 1000; i++)
            {
                var text = $"TOP-SECRET-OUTSIDE-{i}";
                var path = Path.Combine(other, "secret.txt");
                File.WriteAllText(path, text + "\n");
                var hash = Plain(other, "hash-object", "-w", "--", path).Output.Trim();
                if (!Directory.Exists(Path.Combine(repo, ".git", "objects", hash[..2])))
                    return (hash, text);
            }

            throw new InvalidOperationException("no blob outside the repository's object folders in 1000 tries");
        }

        [Fact]
        public async Task Container_ReadsAGrantedRepository()
        {
            Need();
            var git = await MakeAsync();
            var repo = NewRepo("granted", true);
            var head = Plain(repo, "rev-parse", "HEAD").Output.Trim();

            var log = await git.RunLinesAsync(repo, ["log", "--no-color", "--format=%s", "--", "f.md"], 10, 200, None);
            var diff = await git.RunLinesAsync(repo, ["diff", "--no-color", "HEAD~1", "HEAD", "--", "f.md"], 100, 200,
                None);
            var blob = await git.RunBytesAsync(repo, ["cat-file", "blob", "HEAD:f.md"], 1024, None);
            var probe = new GitCommitProbe(git);

            Assert.Equal(0, log.Code);
            Assert.Equal(["granted-two", "granted-one"], log.Lines, StringComparer.Ordinal);
            Assert.Equal(0, diff.Code);
            Assert.Contains("+line 2 changed", diff.Lines, StringComparer.Ordinal);
            Assert.Equal((0, "line one\nline 2 changed\n"), (blob.Code, Encoding.UTF8.GetString(blob.Output)));
            Assert.True(await probe.ExistsAsync(repo, head, None)); // rev-parse --verify
            Assert.False(await probe.RefExistsAsync(repo, "no-such-branch", None));
        }

        [Fact]
        public async Task Container_RefusesARepositoryNotGranted()
        {
            Need();
            var git = await MakeAsync();
            var repo = NewRepo("closed", false);
            Assert.Contains("closed-two", Plain(repo, "log", "--format=%s").Output,
                StringComparison.Ordinal); // control: outside the container

            var log = await git.RunLinesAsync(repo, ["log", "--no-color", "--format=%s"], 10, 200, None);

            Assert.NotEqual(0, log.Code);
            Assert.DoesNotContain("closed-", string.Join('\n', log.Lines) + log.Error, StringComparison.Ordinal);
        }

        [Fact]
        public async Task Container_Alternates_OutsideObjectsNotRead()
        {
            Need();
            var git = await MakeAsync();
            var repo = NewRepo("granted", true);
            var other = NewRepo("other", false);
            var (hash, secret) = Secret(repo, other);
            await File.WriteAllTextAsync(Path.Combine(repo, ".git", "objects", "info", "alternates"),
                other.Replace('\\', '/') + "/.git/objects\n", TestContext.Current.CancellationToken);
            Assert.Contains(secret, Plain(repo, "cat-file", "blob", hash).Output,
                StringComparison.Ordinal); // control: outside the container

            var blob = await git.RunBytesAsync(repo, ["cat-file", "blob", hash], 1024, None);
            var own = await git.RunLinesAsync(repo, ["log", "--no-color", "--format=%s"], 10, 200, None);

            Assert.NotEqual(0, blob.Code);
            Assert.DoesNotContain(secret, Encoding.UTF8.GetString(blob.Output) + blob.Error, StringComparison.Ordinal);
            Assert.Equal((0, 2), (own.Code, own.Lines.Count)); // its own history still reads
        }

        [Fact]
        public async Task Container_JunctionInObjects_OutsideObjectsNotRead()
        {
            Need();
            var git = await MakeAsync();
            var repo = NewRepo("granted", true);
            var other = NewRepo("other", false);
            var (hash, secret) = Secret(repo, other);
            Junction(Path.Combine(repo, ".git", "objects", hash[..2]),
                Path.Combine(other, ".git", "objects", hash[..2]));
            Assert.Contains(secret, Plain(repo, "cat-file", "blob", hash).Output,
                StringComparison.Ordinal); // control: outside the container

            var blob = await git.RunBytesAsync(repo, ["cat-file", "blob", hash], 1024, None);

            Assert.NotEqual(0, blob.Code);
            Assert.DoesNotContain(secret, Encoding.UTF8.GetString(blob.Output) + blob.Error, StringComparison.Ordinal);
        }
    }

    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Part2 : GitContainerTests
    {
        /// <summary>
        ///     <c>cmd\git.exe</c> of Git for Windows is a wrapper: the tree is waited for until the real git child is there.
        /// </summary>
        private static async Task<List<Process>> TreeAsync(int id)
        {
            var wrapper = string.Equals(Path.GetFileName(Path.GetDirectoryName(GitPath)), "cmd",
                StringComparison.OrdinalIgnoreCase);
            var tree = Tree(id);
            if (wrapper)
                await Poll.UntilAsync(() =>
                        {
                            tree = Tree(id);
                            return tree.Count(p => string.Equals(Name(p), "git", StringComparison.Ordinal)) >= 2;
                        },
                    "the wrapper's child git", TestTimeouts.Hang, None);
            return [.. tree.Select(Open).OfType<Process>()];
        }

        /// <summary>The tree must be gone before the caller closes git's stdin, which alone would let git exit.</summary>
        private static async Task EndedWhileStdinIsOpenAsync(List<Process> tree, CancellationToken stop)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, stop);
            }
            catch (OperationCanceledException)
            {
                await AssertGoneAsync(tree);
                throw;
            }
        }

        [Fact]
        public async Task Container_FileOutsideEveryGrant_NotRead()
        {
            Need();
            var git = await MakeAsync();
            var outside = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName,
                "secret.txt");
            await File.WriteAllTextAsync(outside, "TOP-SECRET-FILE\n", TestContext.Current.CancellationToken);
            var scratch = git.NewScratch();
            var inside = Path.Combine(scratch, "a");
            await File.WriteAllTextAsync(inside, "a\n", TestContext.Current.CancellationToken);
            Assert.Contains("TOP-SECRET-FILE", Plain(_root, "diff", "--no-index", "--", inside, outside).Output,
                StringComparison.Ordinal); // control

            var diff = await git.RunInScratchAsync(scratch, ["diff", "--no-index", "--no-color", "--", inside, outside],
                100, 200, None);

            Assert.DoesNotContain("TOP-SECRET-FILE", string.Join('\n', diff.Lines) + diff.Error,
                StringComparison.Ordinal);
            Assert.NotEqual(0, diff.Code);
            Assert.DoesNotContain(diff.Lines,
                l => l.StartsWith('+') && !l.StartsWith("+++", StringComparison.Ordinal)); // no line of it at all
        }

        [Fact]
        public async Task Container_StdinReachesGit()
        {
            Need();
            var repo = NewRepo("granted", true);
            var head = Plain(repo, "rev-parse", "HEAD").Output.Trim();

            var states =
                await new GitCommitProbe(await MakeAsync()).StatesAsync(repo, [head, new string('0', 40)],
                    None); // cat-file --batch-check

            Assert.Equal([SourceState.Present, SourceState.Gone], states.Select(s => s.State));
        }

        [Fact]
        public async Task Container_Timeout_EndsTheTree()
        {
            Need();
            var repo = NewRepo("granted", true);
            var git = new GitProcess(new GitOptions(GitPath, ScratchRoot), GitTestContainer.Name,
                TimeSpan.FromSeconds(2))
            {
                WhileRunning = async (id, stop) =>
                {
                    _tree = await TreeAsync(id);
                    await EndedWhileStdinIsOpenAsync(_tree, stop);
                }
            };

            await Assert.ThrowsAsync<TimeoutException>(() =>
                git.RunAsync(repo, ["cat-file", "--batch-check"], null, None));

            await AssertGoneAsync(_tree);
        }

        [Fact]
        public async Task Container_Cancel_EndsTheTree()
        {
            Need();
            var repo = NewRepo("granted", true);
            using var cancel = new CancellationTokenSource();
            var git = new GitProcess(new GitOptions(GitPath, ScratchRoot), GitTestContainer.Name)
            {
                WhileRunning = async (id, stop) =>
                {
                    _tree = await TreeAsync(id);
                    cancel.CancelAfter(TimeSpan.FromMilliseconds(200));
                    await EndedWhileStdinIsOpenAsync(_tree, stop);
                }
            };

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                git.RunAsync(repo, ["cat-file", "--batch-check"], null, cancel.Token));

            await AssertGoneAsync(_tree);
        }
    }

    private static class NativeMethods
    {
        public const uint SnapProcess = 2;
        public const int BrokenPipe = 109; // ERROR_BROKEN_PIPE

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PeekNamedPipe(SafePipeHandle pipe, IntPtr buffer, uint size, IntPtr read,
            out uint available, IntPtr left);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint processId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool Process32FirstW(SafeFileHandle snapshot, ref ProcessEntry entry);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool Process32NextW(SafeFileHandle snapshot, ref ProcessEntry entry);

        /// <summary><c>PROCESSENTRY32W</c>.</summary>
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct ProcessEntry
        {
            public int Size;
            public uint Usage;
            public int ProcessId;
            public UIntPtr DefaultHeapId;
            public uint ModuleId, Threads;
            public int ParentProcessId, PriorityClassBase;
            public uint Flags;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string ExeFile;
        }
    }
}
