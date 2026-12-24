using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using AgentsHub.Atlas.Probe;
using AgentsHub.Cli.Machine;

namespace AgentsHub.Cli.Tests;

/// <summary>Read-only lookups of the real machine; the probe itself is tested over fake machines in <c>DeployProbeTests</c>.</summary>
public sealed class WindowsDeployMachineTests
{
    [Fact]
    public void WindowsMachine_AccountWithNoName_IsALookupThatFailed()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var account = new WindowsDeployMachine().Account("");
        Assert.NotNull(account);
        Assert.False(account.Read);
    }

    [Fact]
    public void WindowsMachine_ALocalAccount_ReadsEnabledAndDescription()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var account = new WindowsDeployMachine().Account(Environment.UserName);
        Assert.NotNull(account);
        Assert.True(account.Read);
        Assert.True(account.Enabled);
        Assert.NotNull(account.Description);
    }

    [Fact]
    public void LocalNames_OnlyWhatThisPcResolvesByItself()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var pc = Environment.MachineName;
        Assert.Equal([$@"{pc}\svc", @"NT AUTHORITY\svc", @"NT SERVICE\svc", @"BUILTIN\svc"],
            WindowsDeployMachine.LocalNames("svc"));
        Assert.Equal([$@"{pc}\svc"], WindowsDeployMachine.LocalNames(@".\svc"));
        Assert.Equal([$@"{pc}\svc"],
            WindowsDeployMachine.LocalNames(
                $@"{char.ToLowerInvariant(pc[0])}{pc[1..]}\svc"));
        Assert.Equal([@"nt authority\LocalService"], WindowsDeployMachine.LocalNames(@"nt authority\LocalService"));
        Assert.Empty(WindowsDeployMachine.LocalNames(@"CORP\svc"));
        Assert.Empty(WindowsDeployMachine.LocalNames("svc@corp.example"));
    }

    [Fact]
    public void WindowsMachine_AnAccountOfAnotherDomain_IsNotLookedUp()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var account = new WindowsDeployMachine().Account(@"NOSUCHDOMAIN-9B\svc");
        Assert.NotNull(account);
        Assert.Equal((false, null, null), (account.Read, account.Enabled, account.Description));
    }

    [Fact]
    public void WindowsMachine_ALocalAccountNamedWithItsScope_OrAWellKnownOne_IsFound()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var machine = new WindowsDeployMachine();
        var scoped = machine.Account(@".\" + Environment.UserName);
        Assert.NotNull(scoped);
        Assert.Equal((true, true), (scoped.Read, scoped.Enabled));
        Assert.Equal((true, null), (machine.Account("SYSTEM")?.Read, machine.Account("SYSTEM")?.Enabled));
        Assert.True(machine.Account(@"NT AUTHORITY\LocalService")?.Read);
        Assert.Null(machine.Account(@".\AgentsHubNoSuchAccount9b"));
    }

    [Fact]
    public void IsLocalSid_OnlyWhatThisPcNamesByItself()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var machine = new SecurityIdentifier("S-1-5-21-111-222-333");
        Assert.True(WindowsDeployMachine.IsLocalSid(new SecurityIdentifier("S-1-5-18"), machine)); // SYSTEM
        Assert.True(WindowsDeployMachine.IsLocalSid(new SecurityIdentifier("S-1-5-32-544"),
            machine)); // BUILTIN\Administrators
        Assert.True(WindowsDeployMachine.IsLocalSid(
            new SecurityIdentifier("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"),
            machine)); // NT SERVICE
        Assert.True(WindowsDeployMachine.IsLocalSid(new SecurityIdentifier("S-1-1-0"), machine)); // Everyone
        Assert.True(WindowsDeployMachine.IsLocalSid(new SecurityIdentifier("S-1-3-0"), machine)); // CREATOR OWNER
        Assert.True(WindowsDeployMachine.IsLocalSid(new SecurityIdentifier("S-1-5-21-111-222-333-500"),
            machine)); // this PC's account
        Assert.False(WindowsDeployMachine.IsLocalSid(new SecurityIdentifier("S-1-5-21-444-555-666-1105"),
            machine)); // another domain's
        Assert.False(WindowsDeployMachine.IsLocalSid(new SecurityIdentifier("S-1-5-21-111-222-333-500"),
            null)); // the machine's domain unknown
        Assert.False(WindowsDeployMachine.IsLocalSid(new SecurityIdentifier("S-1-12-1-1-2-3-4"),
            machine)); // an Entra ID account
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void IdentityName_AForeignSidStaysASid_ALocalOneIsNamed()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var machine = new SecurityIdentifier("S-1-5-21-111-222-333");
        var asked = new List<string>();

        string Lookup(SecurityIdentifier s)
        {
            asked.Add(s.Value);
            return "named:" + s.Value;
        }

        foreach (var foreign in new[] { "S-1-5-21-444-555-666-1105", "S-1-12-1-1-2-3-4" })
            Assert.Equal(foreign, WindowsDeployMachine.IdentityName(new SecurityIdentifier(foreign), machine, Lookup));
        Assert.Equal("S-1-5-21-111-222-333-500",
            WindowsDeployMachine.IdentityName(new SecurityIdentifier("S-1-5-21-111-222-333-500"), null,
                Lookup));
        Assert.Empty(asked);
        Assert.Equal("named:S-1-5-21-111-222-333-500",
            WindowsDeployMachine.IdentityName(new SecurityIdentifier("S-1-5-21-111-222-333-500"), machine, Lookup));
        Assert.Equal("named:S-1-5-18",
            WindowsDeployMachine.IdentityName(new SecurityIdentifier("S-1-5-18"), machine, Lookup));
        Assert.Equal(["S-1-5-21-111-222-333-500", "S-1-5-18"], asked);
        Assert.DoesNotContain("S-1-", WindowsDeployMachine.IdentityName(new SecurityIdentifier("S-1-5-18"), null),
            StringComparison.Ordinal);
        Assert.NotNull(WindowsDeployMachine.MachineDomain);
        Assert.Equal(WindowsDeployMachine.MachineDomain, WindowsDeployMachine.MachineDomain.AccountDomainSid);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void WindowsMachine_ADirectorysAcl_AForeignEntryIsNeverLookedUp()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
            "aghub-acl-" + Guid.NewGuid().ToString("N")[..8]));
        try
        {
            var asked = new List<string>();
            var machine = new WindowsDeployMachine(s =>
            {
                asked.Add(s.Value);
                return s.Translate(typeof(NTAccount)).Value;
            });
            // the temp folder may inherit another machine's SID and the runner may be a domain account, so the test's directory holds only the well-known entries it writes
            var acl = dir.GetAccessControl();
            acl.SetAccessRuleProtection(true, false);
            foreach (var local in new[] { new SecurityIdentifier("S-1-5-18"), new SecurityIdentifier("S-1-5-32-544") })
                acl.AddAccessRule(new FileSystemAccessRule(local, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None,
                    AccessControlType.Allow));
            dir.SetAccessControl(acl);
            Assert.Equal(UnnamedEntries.None, machine.Path(dir.FullName)!.Unnamed);
            var foreign = new SecurityIdentifier("S-1-5-21-444-555-666-1105");
            acl = dir.GetAccessControl();
            acl.AddAccessRule(new FileSystemAccessRule(foreign, FileSystemRights.Read,
                AccessControlType.Allow));
            dir.SetAccessControl(acl);
            asked.Clear();
            var path = machine.Path(dir.FullName);

            Assert.NotNull(path);
            Assert.Equal((true, UnnamedEntries.OtherDomain), (path.Exists, path.Unnamed));
            Assert.False(string.IsNullOrEmpty(path.Owner));
            Assert.Contains(path.Access!, e => e.StartsWith(foreign.Value + "|", StringComparison.Ordinal));
            Assert.DoesNotContain(foreign.Value, asked, StringComparer.Ordinal);
            Assert.NotEmpty(asked);
        }
        finally
        {
            dir.Delete();
        }
    }

    [Fact]
    public async Task WindowsMachine_UnknownService_ReadsNothing()
    {
        if (!OperatingSystem.IsWindows())
            return;
        Assert.Null(await new WindowsDeployMachine().ServiceAsync("AgentsHubNoSuchService9b",
            TestContext.Current.CancellationToken));
    }
}