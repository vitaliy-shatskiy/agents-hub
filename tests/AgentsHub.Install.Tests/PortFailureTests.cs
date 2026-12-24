using System.ComponentModel;
using System.Security;
using AgentsHub.Install.Grants;
using AgentsHub.Install.Lock;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Publish;
using AgentsHub.Install.Retention;
using AgentsHub.Install.Tests.Fakes;
using AgentsHub.Install.Tests.Fakes.FirstInstall;
using AgentsHub.Install.Tests.Fakes.Grants;
using AgentsHub.Install.Tests.Fakes.Plan;
using AgentsHub.Install.Tests.Fakes.Publish;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.Tests;

/// <summary>
///     The Windows adapters fail with <see cref="Win32Exception" />: a step that goes on, names what remains or rolls back
///     does so on it as on an <see cref="IOException" />. A cancellation is never one.
/// </summary>
public sealed class PortFailureTests
{
    private const string Bin = @"C:\ProgramData\AgentsHub\bin";
    private const string Id = "0123456789abcdef0123456789abcdef";

    private static readonly Dictionary<string, Func<Task>> Sites = new(StringComparer.Ordinal)
    {
        ["first install undo: the object is named, the rest undone"] = UndoOfOneObjectAsync,
        ["first install undo: an event source the registry refuses is named, the rest undone"] = UndoOfTheEventSourceAsync,
        ["first install undo: the journal that stays is named"] = UndoJournalDeleteAsync,
        ["first install: the journal that stays is a warning"] = InstalledJournalDeleteAsync,
        ["first install journal: unreadable"] = JournalReadAsync,
        ["first install journal: its access list unreadable, not trusted"] = JournalTrustAsync,
        ["retention: the listing"] = Sync(RetentionListing),
        ["retention: the rename"] = Sync(RetentionRename),
        ["retention: the delete"] = Sync(RetentionDelete),
        ["upgrade dry run: the bin cleanup"] = Sync(DryRunRetention),
        ["publish: the stage that stays is named"] = PublishStageAsync,
        ["install lock: unreadable, held"] = Sync(LockRead),
        ["swap journal: unreadable"] = Sync(SwapJournalRead),
        ["agent usage: the directory cannot be listed"] = Sync(AgentUsageListing),
        ["link search: an unreadable directory is skipped"] = Sync(LinkSearchListing),
    };

    public static TheoryData<string> SiteNames => [.. Sites.Keys];

    [Theory]
    [MemberData(nameof(SiteNames))]
    public async Task Win32Failure_HandledWhereAnIOExceptionIs(string site)
    {
        Assert.True(Sites.TryGetValue(site, out var check), site);
        await check();
    }

    [Fact]
    public async Task Undo_Cancelled_Escapes()
    {
        var world = new FirstInstallWorld();
        world.Fake.Log.Fail("site probe");
        world.Fake.Log.Fail("account delete aghub", c => new OperationCanceledException(c));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => world.RunAsync(world.Plan(), TestContext.Current.CancellationToken));

        Assert.False(PortFailure.Is(new OperationCanceledException()));
        Assert.False(PortFailure.Is(new TaskCanceledException()));
    }

    private static async Task UndoOfOneObjectAsync()
    {
        var world = new FirstInstallWorld();
        world.Fake.Log.Fail("site probe");
        world.Fake.Log.Fail("service delete AgentsHub");

        var outcome = await world.RunAsync(world.Plan(), TestContext.Current.CancellationToken);

        Assert.Equal(1, outcome.Exit);
        Has(outcome.Lines, "REMAINS: service AgentsHub (injected failure: service delete AgentsHub)");
        Has(outcome.Lines, "undone: account aghub deleted");
        Has(outcome.Lines, $"the journal {FirstInstallWorld.Journal} stays: the next run finishes the undo");
    }

    // the event log adapter searches the registry keys of all logs: one it may not read is a SecurityException
    private static async Task UndoOfTheEventSourceAsync()
    {
        var world = new FirstInstallWorld();
        world.Fake.Log.Fail("site probe");
        world.Fake.Log.Fail($"eventlog delete {RegisteredService.EventSource}", c => new SecurityException($"injected failure: {c}"));

        var outcome = await world.RunAsync(world.Plan(), TestContext.Current.CancellationToken);

        Assert.Equal(1, outcome.Exit);
        Has(outcome.Lines, $"REMAINS: event source {RegisteredService.EventSource} (injected failure");
        Has(outcome.Lines, "undone: account aghub deleted");
        Has(outcome.Lines, $"the journal {FirstInstallWorld.Journal} stays: the next run finishes the undo");
    }

    private static async Task UndoJournalDeleteAsync()
    {
        var world = new FirstInstallWorld();
        world.Fake.Log.Fail("site probe");
        world.Fake.Log.Fail($"file delete {FirstInstallWorld.Journal}");

        var outcome = await world.RunAsync(world.Plan(), TestContext.Current.CancellationToken);

        Assert.Equal(1, outcome.Exit);
        Has(outcome.Lines, $"REMAINS: the journal {FirstInstallWorld.Journal} (injected failure");
    }

    private static async Task InstalledJournalDeleteAsync()
    {
        var world = new FirstInstallWorld();
        world.Fake.Log.Fail($"file delete {FirstInstallWorld.Journal}");

        var outcome = await world.RunAsync(world.Plan(), TestContext.Current.CancellationToken);

        Assert.True(outcome.Exit == 0, string.Join('\n', outcome.Lines));
        Has(outcome.Lines, $"warning: the journal {FirstInstallWorld.Journal} could not be deleted");
    }

    private static Task JournalReadAsync()
    {
        return JournalBlocksAsync($"file read {FirstInstallWorld.Journal}", "cannot be read");
    }

    private static Task JournalTrustAsync()
    {
        return JournalBlocksAsync($"acl read {FirstInstallWorld.Journal}", "cannot be trusted");
    }

    private static async Task JournalBlocksAsync(string call, string why)
    {
        var world = new FirstInstallWorld();
        var plan = world.Plan();
        world.Fake.Files.AddFile(FirstInstallWorld.Journal, "{}"u8.ToArray());
        world.Fake.Log.Fail(call);

        var outcome = await world.RunAsync(plan, TestContext.Current.CancellationToken);

        Assert.Equal(2, outcome.Exit);
        Has(outcome.Lines, $"blocked: the first-install journal {FirstInstallWorld.Journal} {why}");
    }

    private static FakeMachine TwoVersions()
    {
        var fake = new FakeMachine();
        foreach (var name in (string[])["v1", "v2"])
        {
            fake.Files.AddFile($@"{Bin}\{name}\AgentsHub.Core.exe", [1]);
            fake.Time.Advance(TimeSpan.FromMinutes(1));
        }

        return fake;
    }

    private static IReadOnlyList<string> Prune(FakeMachine fake)
    {
        return new BinRetention(fake.Machine, () => Id).Prune(Bin, "v2", [$@"{Bin}\v2"], 0);
    }

    private static void RetentionListing()
    {
        var fake = TwoVersions();
        // what reads bin\current through the link adapter
        fake.Log.Fail($@"link read {Bin}\current");

        Has(new BinRetention(fake.Machine).AfterFirstInstall(Bin, "v2", $@"{Bin}\v2"), "superseded directories of v2 not cleared: injected failure");
    }

    private static void RetentionRename()
    {
        var fake = TwoVersions();
        fake.Log.Fail($@"file move {Bin}\v1 {Bin}\v1.old-{Id}");

        Has(Prune(fake), $@"skipped {Bin}\v1: in use (injected failure");
    }

    private static void RetentionDelete()
    {
        var fake = TwoVersions();
        fake.Log.Fail($@"file delete-tree {Bin}\v1.old-{Id}");

        Has(Prune(fake), $@"left behind {Bin}\v1.old-{Id} (injected failure");
    }

    private static void DryRunRetention()
    {
        var golden = new GoldenMachine();
        golden.Retention.Failure = new Win32Exception(5, "denied");

        var outcome = InstallPlanner.Plan(GoldenMachine.Inputs(), golden.Fake.Machine, golden.Seams);

        Assert.IsType<Planned>(outcome);
        Assert.Contains(outcome.Lines, l => l.Contains(@"the bin\ cleanup could not be listed: denied", StringComparison.Ordinal));
    }

    private static async Task PublishStageAsync()
    {
        const string stage = Bin + @"\v2";
        var fake = new FakeMachine();
        var build = new FakeBuild(fake);
        fake.Log.Fail($@"file delete-tree {stage}\{DotnetPublish.HookPublish}");
        fake.Log.Fail($"file delete-tree {stage}");

        var thrown = await Assert.ThrowsAsync<IOException>(() =>
            build.Publisher.PublishAsync(FakeBuild.Request(stage), TestContext.Current.CancellationToken));

        Assert.Contains($"the stage {stage} was not removed", thrown.Message, StringComparison.Ordinal);
    }

    private static void LockRead()
    {
        const string path = @"C:\ProgramData\AgentsHub\install.lock";
        var fake = new FakeMachine();
        fake.Files.AddFile(path, "{}"u8.ToArray());
        fake.Log.Fail($"file read {path}");

        Assert.Equal(new LockHolder(0, "unreadable", true), new InstallLock(fake.Machine).Holder(path));
    }

    private static void SwapJournalRead()
    {
        const string path = Bin + @"\swap-journal.json";
        var fake = new FakeMachine();
        fake.Files.AddFile(path, "{}"u8.ToArray());
        Assert.NotNull(SwapJournalFile.TryRead(fake.Machine.Files, path));
        fake.Log.Fail($"file read {path}");

        Assert.Null(SwapJournalFile.TryRead(fake.Machine.Files, path));
    }

    private static void AgentUsageListing()
    {
        var world = new GrantWorld();
        world.File(GrantWorld.Snapshot);
        var dir = Path.GetDirectoryName(GrantWorld.Snapshot);
        world.Fake.Log.Fail($"file list {dir}");

        Assert.StartsWith($"its directory {dir} cannot be listed (injected failure",
            AgentUsageGrant.Refusal(world.Guard, GrantWorld.Snapshot, "T", [GrantWorld.DataDir], GoldenMachine.PowerShellCommands), StringComparison.Ordinal);
    }

    private static void LinkSearchListing()
    {
        var world = new GrantWorld();
        const string locked = GrantWorld.Root0 + @"\a";
        const string link = GrantWorld.Root0 + @"\link";
        world.Dir(locked);
        world.Junction(link, @"C:\elsewhere");
        world.Fake.Log.Fail($"file list {locked}");

        var plan = MemoryRootGrants.Plan(world.Guard, [new MemoryRoot(0, GrantWorld.Root0, "personal", null)], GrantWorld.Account, [GrantWorld.Account], 100);

        Assert.Contains(world.Fake.Log.Calls, c => string.Equals(c, $"file list {locked}", StringComparison.Ordinal));
        Assert.NotEmpty(plan);
    }

    private static Func<Task> Sync(Action check)
    {
        return () =>
        {
            check();
            return Task.CompletedTask;
        };
    }

    private static void Has(IReadOnlyList<string> lines, string start)
    {
        Assert.True(lines.Any(l => l.StartsWith(start, StringComparison.Ordinal)), $"no line '{start}...' in:\n{string.Join('\n', lines)}");
    }
}
