using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Tests.Fakes;

/// <summary>What the step tests rely on: calls in order, failures by name, state changed only by a call that passed.</summary>
public sealed class FakeMachineTests
{
    private const string Hub = "AgentsHub";

    private static FakeMachine Running()
    {
        var fake = new FakeMachine();
        fake.Services.Set(new ServiceFacts(Hub, ServiceState.Running, ServiceStartMode.Automatic, true,
            @"C:\ProgramData\AgentsHub\bin\v1\AgentsHub.Core.exe", @".\aghub", 3000));
        return fake;
    }

    [Fact]
    public void Calls_ReadsAndWrites_InOrder_WritesOnlyTheChanges()
    {
        var fake = Running();

        fake.Machine.Services.Query(Hub);
        fake.Machine.Services.Stop(Hub);
        fake.Machine.Services.Start(Hub);

        Assert.Equal([$"service query {Hub}", $"service stop {Hub}", $"service start {Hub}"], fake.Log.Calls);
        Assert.Equal([$"service stop {Hub}", $"service start {Hub}"], fake.Log.Writes);
    }

    [Theory]
    [InlineData(@"C:\Windows\System32\icacls.exe")]
    [InlineData(@"C:\Windows\System32\TAKEOWN.EXE")]
    public async Task RunAsync_AnAclTool_FailsWithoutAnswering(string tool)
    {
        var fake = new FakeMachine();
        var request = new ProcessRequest(tool, ["C:\\x", "/grant", "*S-1-5-18:R"], null, new Dictionary<string, string?>(StringComparer.Ordinal), [], null);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fake.Machine.Processes.RunAsync(request, CancellationToken.None));

        Assert.Contains("IAccessControl", error.Message, StringComparison.Ordinal);
        Assert.Empty(fake.Processes.Requests);
    }

    [Fact]
    public void Fail_ByName_RecordsTheCallThenThrows_StateUnchanged()
    {
        var fake = Running();
        fake.Log.Fail($"service stop {Hub}");

        var error = Assert.Throws<System.ComponentModel.Win32Exception>(() => fake.Machine.Services.Stop(Hub));

        Assert.Equal($"injected failure: service stop {Hub}", error.Message);
        Assert.Equal([$"service stop {Hub}"], fake.Log.Calls);
        Assert.Equal(ServiceState.Running, fake.Services.Query(Hub)?.State);
    }

    [Fact]
    public void Fail_WithAnException_ThrowsIt_HealedCallPasses()
    {
        var fake = new FakeMachine();
        fake.Files.AddDirectory(@"C:\ProgramData\AgentsHub");
        const string journal = @"C:\ProgramData\AgentsHub\swap-journal.json";
        fake.Log.Fail($"file write-atomic {journal}", c => new IOException("sharing violation: " + c));

        Assert.Throws<IOException>(() => fake.Machine.Files.WriteAtomic(journal, "{}"u8));
        Assert.Null(fake.Files.Stat(journal));

        fake.Log.Heal($"file write-atomic {journal}");
        fake.Machine.Files.WriteAtomic(journal, "{}"u8);

        Assert.Equal("{}"u8.ToArray(), fake.Files.Read(journal));
    }

    [Fact]
    public void Files_MoveADirectory_TakesEverythingBelowAlong()
    {
        var fake = new FakeMachine();
        fake.Files.AddFile(@"C:\d\data\hub.db", [1]);
        fake.Files.AddFile(@"C:\d\data\hub.db-wal", [2]);
        fake.Files.AddDirectory(@"C:\d\failed-swap");

        fake.Machine.Files.Move(@"C:\d\data", @"C:\d\failed-swap\x");

        Assert.Equal([@"C:\d\failed-swap\x\hub.db", @"C:\d\failed-swap\x\hub.db-wal"],
            fake.Files.List(@"C:\d\failed-swap\x"));
        Assert.Null(fake.Files.Stat(@"C:\d\data"));
    }

    [Fact]
    public void AccessControl_GrantThenRevoke_MergesIntoTheOwnEntryAndLeavesTheRest()
    {
        var fake = new FakeMachine();
        const string root = @"C:\memory";
        const string account = FakeAccounts.MachineDomain + "-1100";
        const AceInheritance inherit = AceInheritance.ObjectInherit | AceInheritance.ContainerInherit;
        fake.AccessControl.Set(root, new SecurityFacts("S-1-5-32-544", false,
            [new AccessEntry("S-1-5-18", AceKind.Allow, 0x1F01FF, inherit)], "O:BA"));

        fake.Machine.AccessControl.Grant(root, new AccessEntry(account, AceKind.Allow, 0x120089, inherit));
        fake.Machine.AccessControl.Grant(root, new AccessEntry(account, AceKind.Allow, 0x100116, inherit));
        fake.Machine.AccessControl.Revoke(root, new AccessEntry(account, AceKind.Allow, 0x120089, inherit));

        Assert.Equal(
            [
                new AccessEntry("S-1-5-18", AceKind.Allow, 0x1F01FF, inherit),
                new AccessEntry(account, AceKind.Allow, 0x100116, inherit),
            ],
            fake.AccessControl.Read(root)?.Dacl);
    }
}
