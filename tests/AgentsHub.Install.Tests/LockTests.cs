using System.Globalization;
using System.Text;
using AgentsHub.Install.Lock;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes;
using AgentsHub.Install.Tests.Fakes.Plan;

namespace AgentsHub.Install.Tests;

/// <summary>The install lock: a live holder blocks with exit 2; a dead, reused or long-unreadable one is taken over.</summary>
public sealed class LockTests
{
    private const string LockPath = @"C:\ProgramData\AgentsHub\install.lock";
    private static readonly DateTimeOffset OtherStarted = new(2026, 12, 21, 11, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SecondRun_Exit2_DeadOrReusedHolderTakenOver()
    {
        // a first run holds the lock: the second run's preflight blocks with exit 2, and its take is refused
        var golden = new GoldenMachine();
        var fake = golden.Fake;
        Arrange(fake, pid: 200, OtherStarted);
        fake.Processes.Add(new ProcessFacts(200, OtherStarted, @"C:\x\aghub.exe"));
        AddSelf(fake);

        var second = InstallPlanner.Plan(GoldenMachine.Inputs(), fake.Machine, golden.Seams);

        Assert.Equal(2, second.Exit);
        Assert.Contains($"blocked: another install run holds {LockPath} (process 200, started 2026-12-21 11:00:00 UTC)", second.Lines, StringComparer.Ordinal);
        var held = Assert.IsType<LockHeld>(new InstallLock(fake.Machine).Enter(LockPath));
        Assert.Equal($"another run holds {LockPath} (process 200, started 2026-12-21 11:00:00 UTC)", held.Reason);

        // the holder's process is gone: taken over, the lock now names this process
        fake.Processes.Exit(200);
        AssertTakenOver(fake);

        // the pid now belongs to a process started at another moment (a reused id): taken over
        var reused = new FakeMachine();
        Arrange(reused, pid: 200, OtherStarted);
        reused.Processes.Add(new ProcessFacts(200, OtherStarted.AddSeconds(5), @"C:\x\other.exe"));
        Assert.False(new InstallLock(reused.Machine).Holder(LockPath)?.Alive);
        AssertTakenOver(reused);
    }

    [Fact]
    public void Holder_UnreadableLock_HeldSixtySecondsThenTakenOver()
    {
        var fake = new FakeMachine();
        fake.Files.AddFile(LockPath, "{\"pid\":"u8.ToArray());
        AddSelf(fake);
        var installLock = new InstallLock(fake.Machine);

        Assert.IsType<LockHeld>(installLock.Enter(LockPath));
        Assert.Equal(new LockHolder(0, "unreadable", true), installLock.Holder(LockPath));

        fake.Time.Advance(InstallLock.UnreadableHeld);

        Assert.IsType<LockTaken>(installLock.Enter(LockPath));
    }

    [Fact]
    public void Exit_AnotherRunsLock_LeftAlone_OwnLockRemoved()
    {
        var fake = new FakeMachine();
        Arrange(fake, pid: 200, OtherStarted);
        fake.Processes.Add(new ProcessFacts(200, OtherStarted, null));
        AddSelf(fake);
        var installLock = new InstallLock(fake.Machine);

        installLock.Exit(LockPath);
        Assert.NotNull(fake.Files.Stat(LockPath));

        fake.Processes.Exit(200);
        Assert.IsType<LockTaken>(installLock.Enter(LockPath));
        installLock.Exit(LockPath);
        Assert.Null(fake.Files.Stat(LockPath));
    }

    private static void AssertTakenOver(FakeMachine fake)
    {
        AddSelf(fake);
        var installLock = new InstallLock(fake.Machine);

        Assert.IsType<LockTaken>(installLock.Enter(LockPath));

        var holder = installLock.Holder(LockPath);
        Assert.Equal(fake.Processes.Self.Id, holder?.ProcessId);
        Assert.True(holder?.Alive);
    }

    private static void Arrange(FakeMachine fake, int pid, DateTimeOffset started)
    {
        fake.Files.AddFile(LockPath, Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
            $"{{\"pid\":{pid},\"started\":\"{started.UtcDateTime:o}\"}}")));
    }

    private static void AddSelf(FakeMachine fake)
    {
        if (fake.Machine.Processes.Find(fake.Processes.Self.Id) is null)
            fake.Processes.Add(new ProcessFacts(fake.Processes.Self.Id, FakeMachine.Start.AddMinutes(-1), fake.Processes.Self.ImagePath));
    }
}
