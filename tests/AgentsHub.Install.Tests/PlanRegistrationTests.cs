using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes;
using AgentsHub.Install.Tests.Fakes.Plan;

namespace AgentsHub.Install.Tests;

/// <summary>
///     Switches need an installed hub, and a registered database outside a <c>...\data</c> directory stops the run; neither
///     changes anything.
/// </summary>
public sealed class PlanRegistrationTests
{
    [Fact]
    public void Plan_SwitchesWithoutAnInstalledService_BlockedAtOnceNothingChanged()
    {
        var fake = new FakeMachine();

        var outcome = InstallPlanner.Plan(GoldenMachine.Inputs(new InstallOptions { Enable = ["Graph"] }), fake.Machine,
            new PlanSeams(new FakeGrantPlanner(), new FakeRetentionPreview(), new FakePlanReads()));

        Assert.IsType<Blocked>(outcome);
        Assert.Equal(2, outcome.Exit);
        Assert.Contains(outcome.Lines, l => l.Contains("service AgentsHub is not installed: -Enable and -Disable change an installed hub",
            StringComparison.Ordinal));
        Assert.Empty(fake.Log.Writes);
    }

    [Fact]
    public void Plan_RegisteredDatabaseOutsideAData_FailsNamingTheDataDirOptionNothingChanged()
    {
        var golden = new GoldenMachine();
        var environment = golden.Fake.Registry.ReadMultiString(RegisteredService.Key, "Environment") ?? [];
        string[] moved = [.. environment.Select(l => l.StartsWith("Hub__DataPath=", StringComparison.Ordinal) ? @"Hub__DataPath=D:\hub\hub.db" : l)];
        Assert.NotEqual(environment, moved);
        golden.Fake.Registry.Set(RegisteredService.Key, "Environment", moved);
        var writes = golden.Fake.Log.Writes.Count;

        var outcome = InstallPlanner.Plan(GoldenMachine.Inputs(), golden.Fake.Machine, golden.Seams);

        Assert.NotEqual(0, outcome.Exit);
        Assert.Contains(outcome.Lines, l => l.Contains(@"the existing service keeps its database at D:\hub\hub.db, not in a ...\data directory: pass -DataDir",
            StringComparison.Ordinal));
        Assert.Equal(writes, golden.Fake.Log.Writes.Count);
    }
}
