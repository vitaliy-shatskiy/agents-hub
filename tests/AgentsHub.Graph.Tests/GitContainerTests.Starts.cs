using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>Handle inheritance, the start gate, the self-check and the container registration.</summary>
public abstract partial class GitContainerTests
{
    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only; a nested class is its own collection, run in parallel")]
    [Trait("Category", "Integration")]
    public sealed class Part3 : GitContainerTests
    {
        /// <summary>An inheritable handle of the hub's is not git's: the pipe ends while git still runs.</summary>
        /// <remarks>
        ///     The pipe is made, git started and the write end closed under <see cref="ChildStarts.Gate" />, so no other test's
        ///     child holds it; <c>PeekNamedPipe</c> asks at once, never a wait a loaded machine can lose.
        /// </remarks>
        [Fact]
        public async Task Container_OnlyThePipeHandlesAreInherited()
        {
            Need();
            var repo = NewRepo("granted", true);
            var ended = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            AnonymousPipeServerStream? pipe = null;
            var git = new GitProcess(new GitOptions(GitPath, ScratchRoot), GitTestContainer.Name)
            {
                WhileRunning = (_, _) =>
                {
                    pipe!.DisposeLocalCopyOfClientHandle(); // set before the run: the callback runs inside RunAsync
                    ended.SetResult(WriterGone(pipe));
                    return Task.CompletedTask;
                }
            };

            // the start-up checks first: the run below then reaches git's start without yielding, under the gate
            Assert.Null(await git.StartAsync(None));
            Task<(int Code, string Output, string Error)> run;
            bool checkedUnderGate;
            lock (ChildStarts.Gate)
            {
                pipe = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
                run = git.RunAsync(repo, ["cat-file", "--batch-check"], "HEAD\n", None);
                checkedUnderGate = ended.Task.IsCompleted;
            }

            using (pipe)
            {
                Assert.True(checkedUnderGate, "git was not started and checked before the gate was let go");
                Assert.Equal(0, (await run).Code);
                Assert.True(await ended.Task, "git held a handle that was not one of its three pipes");
            }

            // control: the same pipe arrangement, a child started with every inheritable handle
            var start = TestGit.StartInfo(GitPath!, repo, ["cat-file", "--batch-check"]);
            AnonymousPipeServerStream control;
            Process child;
            lock (ChildStarts.Gate)
            {
                control = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
                child = Process.Start(start)!;
                control.DisposeLocalCopyOfClientHandle();
            }

            using (control)
            using (child)
            {
                var held = !WriterGone(control);
                child.StandardInput.Close();
                await child.WaitForExitAsync(None);
                Assert.True(held, "the control child did not inherit the pipe: the test proves nothing");
                Assert.True(WriterGone(control), "the control child's exit did not end the pipe");
            }
        }

        /// <summary>True when no process holds a write end of <paramref name="pipe" /> any more.</summary>
        private static bool WriterGone(AnonymousPipeServerStream pipe)
        {
            return !NativeMethods.PeekNamedPipe(pipe.SafePipeHandle, IntPtr.Zero, 0, IntPtr.Zero, out _, IntPtr.Zero)
                   && Marshal.GetLastPInvokeError() == NativeMethods.BrokenPipe;
        }

        /// <summary>
        ///     While <see cref="ChildStarts.Gate" /> is held git is not started, so no inheriting child gets an end of its pipes.
        /// </summary>
        [Fact]
        public async Task StartGate_HeldByAnotherStart_GitWaits()
        {
            Need();
            var git = await GitTestContainer.StartedAsync(None);
            var repo = NewRepo("granted", true);
            using var held = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var other = new Thread(() =>
            {
                lock (ChildStarts.Gate)
                {
                    held.Set();
                    release.Wait(TimeSpan.FromSeconds(30));
                }
            });
            other.Start();
            Task<GitLines> call;
            var thread = 0;
            try
            {
                Assert.True(held.Wait(TimeSpan.FromSeconds(10), None));
                call = Task.Run(() =>
                {
                    Volatile.Write(ref thread, Environment.CurrentManagedThreadId); // the start runs on it up to the gate
                    return git.RunLinesAsync(repo, ["log", "--no-color", "--format=%s"], 10, 200, None);
                }, None);
                await Poll.UntilAsync(() => Volatile.Read(ref thread) is > 0 and var t && ChildStarts.IsWaiting(t),
                    "git's start to wait at the gate", TestTimeouts.Hang, None);
                Assert.False(call.IsCompleted, "git ran while another start held the gate");
            }
            finally
            {
                release.Set();
                other.Join();
            }

            Assert.Equal(0, (await call.WaitAsync(TestTimeouts.Hang, None)).Code);
        }

        [Fact]
        public async Task SelfCheck_Fails_Problem_NothingStarted()
        {
            Need();
            var repo = GitSkeleton.Make(Path.Combine(_root, "granted"));
            Assert.Null(await (await MakeAsync()).StartAsync(None)); // control: with the grant the same scratch root passes
            var scratch = new DirectoryInfo(ScratchRoot);
            var access = scratch.GetAccessControl(AccessControlSections.Access);
            access.PurgeAccessRules(GitContainer.SidOf(GitTestContainer.Name));
            scratch.SetAccessControl(access);

            // a scratch root the container cannot read (a deny rule for a container's SID does not do it: the system applies none)
            var git = new GitProcess(new GitOptions(GitPath, ScratchRoot), GitTestContainer.Name, grantScratch: false);

            var problem = await git.StartAsync(None);
            Assert.Contains("scratch folder", problem, StringComparison.Ordinal);
            var thrown =
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    git.RunLinesAsync(repo, ["log"], 10, 200, None));
            Assert.Equal(problem, thrown.Message);
            Assert.Throws<InvalidOperationException>(git.NewScratch);
            Assert.Equal(0, git.Starts);
        }

        [Fact]
        public async Task SelfCheck_RunsAtTheStart_ARunBeforeItStillRefuses()
        {
            Need();
            var repo = GitSkeleton.Make(Path.Combine(_root, "granted"));
            var scratch = Directory.CreateDirectory(ScratchRoot);
            var access = scratch.GetAccessControl(AccessControlSections.Access);
            access.PurgeAccessRules(GitContainer.SidOf(GitTestContainer.Name));
            scratch.SetAccessControl(access);
            var git = new GitProcess(new GitOptions(GitPath, ScratchRoot), GitTestContainer.Name, grantScratch: false);
            // built, not started: the checks have not run, so nothing is handed out yet
            Assert.Contains("not checked yet",
                Assert.Throws<InvalidOperationException>(git.NewScratch).Message, StringComparison.Ordinal);

            // a run before anyone awaited the start runs the checks itself, and refuses with their problem
            var thrown =
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    git.RunLinesAsync(repo, ["log"], 10, 200, None));

            Assert.Contains("scratch folder", thrown.Message, StringComparison.Ordinal);
            Assert.Equal(await git.StartAsync(None), thrown.Message);
            Assert.Equal(0, git.Starts);
        }

        [Fact]
        public async Task NoGitConfigured_NothingRegistered()
        {
            Need();
            var name = "AgentsHub.Git.tests." + Guid.NewGuid().ToString("N")[..12];
            try
            {
                var none = new GitProcess(new GitOptions(null, ScratchRoot), name);
                var missing = new GitProcess(new GitOptions(Path.Combine(_root, "no-such-git.exe"), ScratchRoot), name);

                Assert.NotNull(await none.StartAsync(None));
                Assert.NotNull(await missing.StartAsync(None));
                Assert.False(GitTestContainer.Registered(name));
                Assert.False(Directory.Exists(ScratchRoot)); // nothing made, nothing granted

                Assert.Null(await new GitProcess(new GitOptions(GitPath, ScratchRoot), name)
                    .StartAsync(None)); // control: a usable git registers it
                Assert.True(GitTestContainer.Registered(name));
            }
            finally
            {
                GitTestContainer.Remove(name);
            }

            Assert.False(GitTestContainer.Registered(name));
        }

        [Fact]
        public async Task ContainerCannotBeMade_Problem_NoStartOutside()
        {
            Need();
            var repo = GitSkeleton.Make(Path.Combine(_root, "granted"));
            var name = @"no\such*container " + new string('x', 80); // no profile of such a name can be registered

            var git = new GitProcess(new GitOptions(GitPath, ScratchRoot), name);

            Assert.Contains("no container", await git.StartAsync(None), StringComparison.Ordinal);
            await Assert.ThrowsAsync<InvalidOperationException>(() => git.RunLinesAsync(repo, ["log"], 10, 200, None));
            Assert.Equal(SourceState.Unknown,
                Assert.Single(await new GitCommitProbe(git).StatesAsync(repo, [new string('0', 40)], None)).State);
            Assert.Equal(0, git.Starts);
            Assert.False(GitTestContainer.Registered(name));
        }

        [Fact]
        public async Task ScratchGrant_SetAgainAtBuild()
        {
            Need();
            await MakeAsync();
            var sid = GitContainer.SidOf(GitTestContainer.Name);
            var scratch = new DirectoryInfo(ScratchRoot);
            var access = scratch.GetAccessControl(AccessControlSections.Access);
            Assert.Contains(Rules(access), r => r.IdentityReference.Equals(sid)); // control: the first build granted it
            access.PurgeAccessRules(sid); // what an installer does when it resets the data folder's access lists
            scratch.SetAccessControl(access);
            Assert.DoesNotContain(Rules(scratch.GetAccessControl(AccessControlSections.Access)),
                r => r.IdentityReference.Equals(sid));

            var again = GitTestContainer.Process(GitPath, ScratchRoot);

            var rule = Assert.Single(Rules(scratch.GetAccessControl(AccessControlSections.Access)),
                r => r.IdentityReference.Equals(sid));
            Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
            Assert.True(rule.FileSystemRights.HasFlag(FileSystemRights.ReadAndExecute));
            Assert.Equal(InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, rule.InheritanceFlags);
            Assert.Null(await again.StartAsync(None));

            static IEnumerable<FileSystemAccessRule> Rules(DirectorySecurity security)
            {
                return security.GetAccessRules(true, false, typeof(SecurityIdentifier))
                    .Cast<FileSystemAccessRule>();
            }
        }
    }
}
