using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using AgentsHub.Contracts.Security;
using Grpc.Core;
using Microsoft.Win32;

namespace AgentsHub.Cli.Tests;

[SupportedOSPlatform("windows")]
public class TransportSecurityTests
{
    private static readonly SecurityIdentifier HubSid = new("S-1-5-21-1111111111-2222222222-3333333333-1001");
    private static readonly SecurityIdentifier OwnerSid = new("S-1-5-21-1111111111-2222222222-3333333333-1002");
    private static SecurityIdentifier CurrentUser => WindowsIdentity.GetCurrent().User!;
    private static string AbsentService => $"AgentsHub-absent-{Guid.NewGuid():N}";

    [Fact]
    public void PipeSecurity_DeniesCreateInstanceToOwner()
    {
        var security = PipeSecurityFactory.Create(HubSid, OwnerSid);

        Assert.Equal(HubSid, security.GetOwner(typeof(SecurityIdentifier)));
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
        Assert.All(rules, r => Assert.Equal(AccessControlType.Allow, r.AccessControlType));
        Assert.Equal([HubSid, OwnerSid], rules.Select(r => (SecurityIdentifier)r.IdentityReference).Order().ToList());
        var hub = rules.Single(r => r.IdentityReference == HubSid).PipeAccessRights;
        var owner = rules.Single(r => r.IdentityReference == OwnerSid).PipeAccessRights;
        Assert.Equal(PipeAccessRights.FullControl, hub);
        Assert.Equal(PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, owner);
        Assert.Equal((PipeAccessRights)0,
            owner & (PipeAccessRights.CreateNewInstance | PipeAccessRights.ChangePermissions |
                     PipeAccessRights.TakeOwnership));
    }

    [Fact]
    public void PipeSecurity_OneAccount_HasFullControl()
    {
        var security = PipeSecurityFactory.Create(HubSid, HubSid);

        var rule = Assert.Single(security.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<PipeAccessRule>());
        Assert.Equal((HubSid, PipeAccessRights.FullControl),
            ((SecurityIdentifier)rule.IdentityReference, rule.PipeAccessRights));
    }

    [Fact]
    public void ExpectedSid_DevModeIsCurrentUser_WhenServiceKeyAbsent()
    {
        Assert.Equal(CurrentUser, ServerIdentity.ExpectedSid(ServerIdentity.DefaultPipeName, AbsentService));
    }

    // neither service key has an Environment value, so each one's pipe is the default name
    [Theory]
    [InlineData("Schedule", "agents-hub", "S-1-5-18")] // ObjectName LocalSystem
    [InlineData("EventLog", "AGENTS-HUB", "S-1-5-19")] // ObjectName NT AUTHORITY\LocalService; pipe names ignore case
    public void ExpectedSid_OnTheServicePipe_IsTheServiceAccount(string service, string pipeName, string sid)
    {
        Assert.Equal(new SecurityIdentifier(sid), ServerIdentity.ExpectedSid(pipeName, service));
    }

    [Fact]
    public void ExpectedSid_OnAnotherPipe_IsCurrentUser_EvenWhenTheServiceExists()
    {
        Assert.Equal(CurrentUser, ServerIdentity.ExpectedSid("agents-hub-test-1", "Schedule"));
    }

    [Fact]
    public void ServicePipeName_IsTheRecordedSetting_ElseTheDefault()
    {
        Assert.Equal("agents-hub", ServerIdentity.ServicePipeName(null));
        Assert.Equal("agents-hub", ServerIdentity.ServicePipeName(["Hub__DataPath=x", "Hub__PipeName="]));
        Assert.Equal("my-pipe", ServerIdentity.ServicePipeName(["Hub__DataPath=x", "hub__pipename=my-pipe"]));
    }

    [Fact]
    public void Translate_DotPrefix_IsALocalAccount()
    {
        Assert.SkipUnless(
            string.Equals(Environment.UserDomainName, Environment.MachineName, StringComparison.OrdinalIgnoreCase),
            "the current user is not a local account");

        Assert.Equal(CurrentUser, ServerIdentity.Translate($@".\{Environment.UserName}"));
    }

    [Fact]
    public async Task VerifyServer_AcceptsADevHubOfTheCurrentUser()
    {
        var name = $"agents-hub-test-{Guid.NewGuid():N}";
        await using var server = OwnPipe(name);
        await using var client = await ConnectAsync(server, name);

        Assert.True(new WindowsTransportSecurity(pipeName: name, serviceName: AbsentService).VerifyServer(client));
        // a registered service claims only its own pipe name
        Assert.True(new WindowsTransportSecurity(pipeName: name, serviceName: "EventLog").VerifyServer(client));
    }

    [Fact]
    public async Task VerifyServer_OnTheServicePipe_RefusesAPipeOwnedByAnotherAccountThanTheService()
    {
        var name = $"agents-hub-test-{Guid.NewGuid():N}";
        await using var server = OwnPipe(name);
        await using var client = await ConnectAsync(server, name);

        // the pipe belongs to the current user; the EventLog service runs as LocalService
        Assert.False(new WindowsTransportSecurity(pipeName: ServerIdentity.DefaultPipeName, serviceName: "EventLog")
            .VerifyServer(client));
    }

    [Fact]
    public async Task VerifyServer_OnAnotherPipe_RefusesAnOwnerThatIsNotTheCurrentUser()
    {
        var name = $"agents-hub-test-{Guid.NewGuid():N}";
        // no explicit descriptor: an elevated process creates it owned by the Administrators group
        await using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        await using var client = await ConnectAsync(server, name);
        Assert.SkipWhen(client.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) == CurrentUser,
            "not elevated: this process cannot create a pipe owned by anyone else");

        Assert.False(new WindowsTransportSecurity(pipeName: name, serviceName: AbsentService).VerifyServer(client));
    }

    [Fact]
    public async Task VerifyServer_FailsClosed_WhenTheExpectedAccountCannotBeResolved()
    {
        using (var driver = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Tcpip"))
        {
            Assert.SkipUnless(driver is not null && driver.GetValue("ObjectName") is null,
                "needs a service key without an account: the Tcpip driver");
        }

        var name = $"agents-hub-test-{Guid.NewGuid():N}";
        await using var server = OwnPipe(name);
        await using var client = await ConnectAsync(server, name);

        Assert.False(new WindowsTransportSecurity(pipeName: ServerIdentity.DefaultPipeName, serviceName: "Tcpip")
            .VerifyServer(client));
    }

    [Fact]
    public async Task VerifyServer_FailsClosed_WhenThePipeCannotBeRead()
    {
        var name = $"agents-hub-test-{Guid.NewGuid():N}";
        await using var server = OwnPipe(name);
        var client = await ConnectAsync(server, name);
        await client.DisposeAsync();

        Assert.False(new WindowsTransportSecurity(pipeName: name, serviceName: AbsentService).VerifyServer(client));
    }

    [Fact]
    public async Task HubClient_LetsTheServerIdentifyItButNotActAsIt()
    {
        var name = $"agents-hub-test-{Guid.NewGuid():N}";
        var ct = TestContext.Current.CancellationToken;
        await using var server = OwnPipe(name);
        var accept = server.WaitForConnectionAsync(ct);
        using var hub = new HubClient(name, new WindowsTransportSecurity(pipeName: name, serviceName: AbsentService),
            TextWriter.Null);
        var call = new Hub.HubClient(hub.Invoker()).ProjectsAsync(new ProjectsRequest(),
            deadline: DateTime.UtcNow.AddSeconds(5), cancellationToken: ct);
        await accept;
        // impersonation needs data read from the pipe first: the client's HTTP/2 preface
        await server.ReadExactlyAsync(new byte[8], ct);

        var level = TokenImpersonationLevel.None;
        server.RunAsClient(() =>
        {
            using var identity = WindowsIdentity.GetCurrent(true);
            level = identity!.ImpersonationLevel;
        });

        Assert.Equal(TokenImpersonationLevel.Identification, level);
        call.Dispose();
    }


    [Fact]
    public async Task HubClient_IdentityMismatch_IsHubDown_WithOneStderrLine()
    {
        var name = $"agents-hub-test-{Guid.NewGuid():N}";
        var ct = TestContext.Current.CancellationToken;
        var servers = Enumerable.Range(0, 2)
            .Select(_ => new NamedPipeServerStream(name, PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
            .ToList();
        try
        {
            var accepts = servers.Select(s => s.WaitForConnectionAsync(ct)).ToList();
            using var error = new StringWriter { NewLine = "\n" };
            using var hub = new HubClient(name, new Refusing(), error);
            var client = new Hub.HubClient(hub.Invoker());

            for (var i = 0; i < 2; i++)
            {
                // the deadline turns a client that does talk to the silent pipe into a failure instead of a hang
                var ex = await Assert.ThrowsAsync<RpcException>(async () =>
                    await client.ProjectsAsync(new ProjectsRequest(), deadline: DateTime.UtcNow.AddSeconds(5),
                        cancellationToken: ct));
                Assert.Equal(StatusCode.Unavailable, ex.StatusCode);
            }

            await Task.WhenAll(accepts);
            Assert.Equal("hub identity mismatch\n", error.ToString());
        }
        finally
        {
            foreach (var s in servers)
                await s.DisposeAsync();
        }
    }

    private static NamedPipeServerStream OwnPipe(string name)
    {
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 0,
            new WindowsTransportSecurity().CreatePipeSecurity());
    }

    private static async Task<NamedPipeClientStream> ConnectAsync(NamedPipeServerStream server, string name)
    {
        var ct = TestContext.Current.CancellationToken;
        var accept = server.WaitForConnectionAsync(ct);
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(TimeSpan.FromSeconds(5), ct);
        await accept;
        return client;
    }

    private sealed class Refusing : ITransportSecurity
    {
        public PipeSecurity? CreatePipeSecurity()
        {
            return null;
        }

        public bool VerifyServer(NamedPipeClientStream s)
        {
            return false;
        }
    }
}