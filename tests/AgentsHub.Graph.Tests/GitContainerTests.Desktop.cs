using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Security.AccessControl;
using System.Security.Principal;
using AgentsHub.Graph.Indexing;

namespace AgentsHub.Graph.Tests;

/// <summary>
///     A hub in a window station its container may not use (a service in session 0) starts git on a desktop of the
///     container's own; on the station's desktop git dies in its DLL start (0xC0000142).
/// </summary>
/// <remarks>
///     A child with no desktop named inherits the parent's start-up desktop, so the service case is shown by naming the
///     station's. Untested: <c>SetSecurityInfo</c> failing on a station opened with WRITE_DAC; no test station can make
///     that call fail.
/// </remarks>
public abstract partial class GitContainerTests
{
    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "xUnit runs public test classes only")]
    [Trait("Category", "Integration")]
    [Collection(StationSwitchRunsAlone.Name)]
    public sealed class Part4 : GitContainerTests
    {
        /// <summary>DESKTOP_ALL_ACCESS: the hub's account on its desktop.</summary>
        private const int DesktopAllAccess = 0x000F01FF;

        /// <summary>The container on its desktop: read and write objects, enumerate, read control.</summary>
        private const int ContainerOnDesktop = 0x000200C1;

        /// <summary>The container on the station: enumerate desktops, read attributes, global atoms, enumerate, read control.</summary>
        private const int ContainerOnStation = 0x00020123;

        /// <summary>WRITE_DAC | WRITE_OWNER: never the container's.</summary>
        private const int WriteDacOrOwner = 0x000C0000;

        /// <summary>On the desktop a service's child inherits (no entry for the container) git dies in its DLL start.</summary>
        [Fact]
        public async Task Start_OnADesktopTheContainerMayNotUse_DllStartFails()
        {
            Need();
            using var station = ServiceLikeStation.Create();
            station.Run(static () => { }); // makes the station's Default desktop
            var name = NewName();
            try
            {
                var container = GitContainer.Register(name);
                using var run = container.Start(GitPath!, ["--version"], Path.GetDirectoryName(GitPath)!, Inherited(),
                    station.Name + @"\Default");
                var output = await run.Output.ReadToEndAsync(TestContext.Current.CancellationToken);
                await run.WaitAsync(TestContext.Current.CancellationToken);

                Assert.Equal("0xC0000142", GitProcess.ExitCodeText(run.ExitCode));
                Assert.Empty(output);
            }
            finally
            {
                GitTestContainer.Remove(name);
            }
        }

        /// <summary>
        ///     The station gains one entry, for this container alone; the desktop admits the hub's account and the container.
        /// </summary>
        [Fact]
        public async Task Start_HubOnAStationTheContainerMayNotUse_GitRunsOnItsOwnDesktop()
        {
            Need();
            using var station = ServiceLikeStation.Create();
            var before = Entries(station.Access());
            var name = NewName();
            try
            {
                GitContainer? container = null;
                station.Run(() => container = GitContainer.Register(name));

                using var run = container!.Start(GitPath!, ["--version"], Path.GetDirectoryName(GitPath)!, Inherited());
                var output = await run.Output.ReadToEndAsync(TestContext.Current.CancellationToken);
                await run.WaitAsync(TestContext.Current.CancellationToken);

                Assert.True(run.ExitCode == 0, $"git exited with {GitProcess.ExitCodeText(run.ExitCode)}");
                Assert.StartsWith("git version", output, StringComparison.Ordinal);
                Assert.StartsWith(station.Name + @"\AgentsHub.Git.", container.Desktop.Path, StringComparison.Ordinal);
                // literal masks, not the product's constants: a wider grant must fail here
                Assert.Equal(new[] { (Account(), DesktopAllAccess), (container.Sid, ContainerOnDesktop) }.Order(),
                    Entries(container.Desktop.Access()).Order());
                Assert.Equal(before.Append((container.Sid, ContainerOnStation)).Order(),
                    Entries(station.Access()).Order());
                Assert.All(
                    Entries(container.Desktop.Access()).Concat(Entries(station.Access()))
                        .Where(e => e.Sid == container.Sid),
                    e => Assert.Equal(0, e.Rights & WriteDacOrOwner));
            }
            finally
            {
                GitTestContainer.Remove(name);
            }
        }

        /// <summary>A station already admitting every container (the interactive one) is left as it is.</summary>
        [Fact]
        public void Register_OnTheInteractiveStation_StationUnchanged_DesktopOfItsOwn()
        {
            Need();
            var name = NewName();
            try
            {
                var container = GitContainer.Register(name);

                Assert.DoesNotContain(Entries(GitDesktop.StationAccess()), e => e.Sid == container.Sid);
                Assert.Equal(2, Entries(container.Desktop.Access()).Count);
                Assert.Contains(@"\AgentsHub.Git.", container.Desktop.Path, StringComparison.Ordinal);
            }
            finally
            {
                GitTestContainer.Remove(name);
            }
        }

        /// <summary>Fail closed: a hub that cannot admit the container to its station starts no git.</summary>
        [Fact]
        public async Task Register_StationAccessCannotBeChanged_NoContainer_NothingStarted()
        {
            Need();
            using var station = ServiceLikeStation.Create(sealedAccess: true);
            var before = Entries(station.Access());
            var name = NewName();
            try
            {
                GitProcess? git = null;
                station.Run(() => git = new GitProcess(new GitOptions(GitPath, ScratchRoot), name));

                Assert.Contains("no container", await git!.StartAsync(None), StringComparison.Ordinal);
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    git.RunLinesAsync(_root, ["--version"], 10, 200, None));
                Assert.Equal(0, git.Starts);
                Assert.Equal(before, Entries(station.Access()));
            }
            finally
            {
                GitTestContainer.Remove(name);
            }
        }

        private static string NewName()
        {
            return "AgentsHub.Git.tests." + Guid.NewGuid().ToString("N")[..12];
        }

        private static SecurityIdentifier Account()
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.User!; // a Windows identity always has a user SID
        }

        /// <summary>Anything but a plain allow entry fails the test.</summary>
        private static List<(SecurityIdentifier Sid, int Rights)> Entries(RawAcl acl)
        {
            return acl.Cast<GenericAce>()
                .Select(e => Assert.IsType<CommonAce>(e))
                .Select(e =>
                {
                    Assert.Equal(AceQualifier.AccessAllowed, e.AceQualifier);
                    return (e.SecurityIdentifier, e.AccessMask);
                })
                .ToList();
        }

        private static Dictionary<string, string> Inherited()
        {
            return Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
                .ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? "", StringComparer.OrdinalIgnoreCase);
        }
    }
}
