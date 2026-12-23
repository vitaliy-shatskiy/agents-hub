using AgentsHub.Install.FirstInstall;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes;
using W = AgentsHub.Install.Tests.Fakes.FirstInstall.FirstInstallWorld;

namespace AgentsHub.Install.Tests;

/// <summary>
///     The applied first install on the fake machine: the steps in order, and for every step a failure and a kill, each
///     leaving the machine as it was: what the run created gone, what it found kept.
/// </summary>
public sealed class FirstInstallTests
{
    private const string Fail = "fail";
    private const string KillAfterIntent = "kill after intent";
    private const string KillMidStep = "kill mid-step";
    private const string Fresh = "fresh";
    private const string FoundWorld = "found";

    /// <summary>By the step names the journal and the FAILED line use.</summary>
    private static readonly string[] Steps =
    [
        "account", "account rights", "data directory", "backup directory", "queue directory access",
        "hook journal directory access", "publish", "event log source", "service", "start", "wait for the pipe (30 s)",
        "pipe owner", "link to the installed version", "rights of the hub account (spec 4.8)", "site",
    ];

    public static TheoryData<string, string, string> Cuts
    {
        get
        {
            var data = new TheoryData<string, string, string>();
            var cases = Steps.SelectMany(_ => new[] { Fail, KillAfterIntent, KillMidStep }, (step, cut) => (step, cut))
                .SelectMany(_ => new[] { Fresh, FoundWorld }, (c, world) => (c.step, c.cut, world));
            foreach (var (step, cut, world) in cases)
                data.Add(step, cut, world);
            return data;
        }
    }

    [Fact]
    public async Task Apply_StepsInOrder_Exit0()
    {
        var world = new W();
        var sid = W.NewSid;
        var stage = $@"{W.DataDir}\bin\{W.Version}";

        var outcome = await world.RunAsync(world.Plan(), TestContext.Current.CancellationToken);

        Assert.True(outcome.Exit == 0, string.Join('\n', outcome.Lines));
        Assert.Equal(Steps, FirstInstaller.StepNames);
        AssertInOrder(world.Fake.Log.Calls,
        [
            "account create aghub",
            .. new[] { "SeServiceLogonRight", "SeDenyInteractiveLogonRight", "SeDenyRemoteInteractiveLogonRight", "SeDenyNetworkLogonRight" }
                .Select(r => $"account add-right {sid} {r}"),
            $"acl protect {W.DataDir} ", $@"file create-directory {W.DataDir}\data", $@"file create-directory {W.DataDir}\secrets",
            $@"file create-directory {W.DataDir}\bin", $"acl set-owner-tree {W.DataDir} ", $"acl reset-below {W.DataDir}",
            $@"acl grant-replacing {W.DataDir}\data {sid}", $@"acl grant-replacing {W.DataDir}\secrets {sid}",
            $"file create-directory {W.BackupDir}", $"acl protect {W.BackupDir} ", $"acl set-owner-tree {W.BackupDir} ",
            $"file create-directory {W.QueueDir}", $"acl grant-replacing {W.QueueDir} {sid}",
            $"file create-directory {W.HookJournalDir}", $"acl grant-replacing {W.HookJournalDir} {sid}",
            $"file create-directory {stage}", "eventlog create AgentsHub.Core Application",
            $@"service create AgentsHub .\aghub {stage}\AgentsHub.Core.exe", "service delayed-auto AgentsHub",
            "service failure-actions AgentsHub 5,5,60 reset 86400",
            @"registry write SYSTEM\CurrentControlSet\Services\AgentsHub Environment", "service start AgentsHub",
            "pipe exists agents-hub", "pipe probe agents-hub", $@"link create-junction {W.DataDir}\bin\current.new-",
            $@"link replace {W.DataDir}\bin\current.new-", $"cli-path check {stage}", $"acl grant {W.Root} {sid}",
            $@"acl grant {W.DataDir}\bin {W.OwnerSid}", "site probe",
        ]);
        Assert.Null(world.Machine.Files.Stat(W.Journal));
        Assert.Contains(outcome.Lines, l => l.StartsWith("installed: service AgentsHub 5e6f7a8b", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Cuts))]
    public async Task FailOrKillAtEveryStep_UndoesOnlyWhatItCreated_KeepsWhatItFound(string step, string cut, string worldKind)
    {
        var ct = TestContext.Current.CancellationToken;
        var found = string.Equals(worldKind, FoundWorld, StringComparison.Ordinal);
        var own = await OwnCallsAsync(step, found, ct);
        var world = new W(found);
        var plan = world.Plan();
        var before = world.Snapshot();

        FirstInstallOutcome outcome;
        if (string.Equals(cut, Fail, StringComparison.Ordinal))
        {
            FailOnce(world.Fake.Log, own[0], c => new InvalidOperationException($"injected failure: {c}"));
            outcome = await world.RunAsync(plan, ct);
            AssertLine(outcome.Lines, $"FAILED step '{step}': injected failure: {own[0]}");
        }
        else
        {
            // a kill: the process stops at that call (after the intent, or with the step half done), nothing runs after it
            var at = string.Equals(cut, KillAfterIntent, StringComparison.Ordinal) ? own[0] : own[^1];
            FailOnce(world.Fake.Log, at, c => new OperationCanceledException($"killed at {c}"));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => world.RunAsync(plan, ct));
            Assert.NotNull(world.Machine.Files.Stat(W.Journal));
            outcome = await world.RunAsync(plan, ct);
            Assert.StartsWith("a first install was cut", outcome.Lines[0], StringComparison.Ordinal);
        }

        Assert.Equal(1, outcome.Exit);
        Assert.DoesNotContain(outcome.Lines, VerbRun.IsRemains);
        // the undo set the found data directory to inherit again: Windows passes the parent's entries down, the fake leaves it to the test
        world.Propagate(W.DataDir);
        Assert.Equal(string.Join('\n', before), string.Join('\n', world.Snapshot()));
        if (found)
            AssertFoundKept(world);
    }

    [Fact]
    public async Task Run_UndoThatFails_RemainsExit1JournalKept_ReRunFinishesIt()
    {
        var ct = TestContext.Current.CancellationToken;
        var world = new W();
        var plan = world.Plan();
        var before = world.Snapshot();
        FailOnce(world.Fake.Log, "site probe");
        FailOnce(world.Fake.Log, "account delete aghub");

        var failed = await world.RunAsync(plan, ct);
        var rerun = await world.RunAsync(plan, ct);

        Assert.Equal(1, failed.Exit);
        AssertLine(failed.Lines, "REMAINS: account aghub (injected failure: account delete aghub)");
        AssertLine(failed.Lines, $"the journal {W.Journal} stays: the next run finishes the undo");
        Assert.Equal(1, rerun.Exit);
        AssertLine(rerun.Lines, "undone: account aghub deleted");
        Assert.DoesNotContain(rerun.Lines, VerbRun.IsRemains);
        Assert.Equal(string.Join('\n', before), string.Join('\n', world.Snapshot()));
    }

    [Fact]
    public async Task KillAtJournalDelete_ReRun_RemovesTheJournalKeepsTheInstall()
    {
        var ct = TestContext.Current.CancellationToken;
        var world = new W();
        var plan = world.Plan();
        FailOnce(world.Fake.Log, $"file delete {W.Journal}", c => new OperationCanceledException($"killed at {c}"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => world.RunAsync(plan, ct));
        world.Fake.Files.AddFile(W.Database, new byte[64]);
        var rerun = await world.RunAsync(plan, ct);

        Assert.DoesNotContain(rerun.Lines, l => l.StartsWith("undone:", StringComparison.Ordinal));
        Assert.NotNull(world.Machine.Services.Query(Plan.RegisteredService.Name));
        Assert.NotNull(world.Machine.Files.Stat(W.DataDir));
        Assert.NotNull(world.Machine.Files.Stat(W.Database));
        Assert.Equal(W.NewSid, world.Machine.Accounts.Find("aghub")?.Sid);
        Assert.Null(world.Machine.Files.Stat(W.Journal));
    }

    [Fact]
    public async Task Run_JournalDeleteFails_WarningLineExit0()
    {
        var world = new W();
        FailOnce(world.Fake.Log, $"file delete {W.Journal}", c => new IOException($"injected failure: {c}"));

        var outcome = await world.RunAsync(world.Plan(), TestContext.Current.CancellationToken);

        Assert.True(outcome.Exit == 0, string.Join('\n', outcome.Lines));
        Assert.Contains(outcome.Lines, l => l.StartsWith($"warning: the journal {W.Journal} could not be deleted", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Run_FoundAccountHeldSomeRights_UndoPutsBackExactlyThose()
    {
        var ct = TestContext.Current.CancellationToken;
        var world = new W(found: true);
        world.Machine.Accounts.AddRight(W.FoundSid, "SeServiceLogonRight");
        world.Machine.Accounts.AddRight(W.FoundSid, "SeBatchLogonRight");
        var plan = world.Plan();
        var before = world.Snapshot();
        FailOnce(world.Fake.Log, "site probe");

        var failed = await world.RunAsync(plan, ct);

        Assert.Equal(1, failed.Exit);
        Assert.DoesNotContain(failed.Lines, VerbRun.IsRemains);
        AssertLine(failed.Lines, $"undone: the rights of {W.FoundSid} put back as they were");
        Assert.Equal(["SeServiceLogonRight", "SeBatchLogonRight"], world.Machine.Accounts.Rights(W.FoundSid));
        world.Propagate(W.DataDir);
        Assert.Equal(string.Join('\n', before), string.Join('\n', world.Snapshot()));
        Assert.Null(world.Machine.Files.Stat(W.Journal));
    }

    [Fact]
    public async Task Run_UnreadableJournal_Exit2NamesTheFileNothingChanged()
    {
        var world = new W();
        var plan = world.Plan();
        world.Fake.Files.AddFile(W.Journal, "{ not json"u8.ToArray());
        var writes = world.Fake.Log.Writes.Count;

        var outcome = await world.RunAsync(plan, TestContext.Current.CancellationToken);

        Assert.Equal(2, outcome.Exit);
        Assert.StartsWith($"blocked: the first-install journal {W.Journal} cannot be read", Assert.Single(outcome.Lines), StringComparison.Ordinal);
        Assert.Equal(writes, world.Fake.Log.Writes.Count);
    }

    [Fact]
    public async Task FinishCutRun_KindWithoutUndo_KeptAndNamedRemains()
    {
        var world = new W();
        world.Fake.Files.AddFile(W.Journal, """
            { "version": 1, "made": [], "steps": [ { "step": "x", "done": true,
              "objects": [ { "kind": "registry", "target": "HKLM\\X", "existed": false, "before": [] } ] } ] }
            """u8.ToArray());

        var outcome = await world.RunAsync(world.Plan(), TestContext.Current.CancellationToken);

        Assert.Equal(1, outcome.Exit);
        AssertLine(outcome.Lines, @"REMAINS: registry HKLM\X: no undo for this kind, kept as it is");
        Assert.NotNull(world.Machine.Files.Stat(W.Journal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Run_JournalAnotherUserCouldWrite_Exit2NamesTheFileNothingChanged(bool fileOwnedByUser)
    {
        var world = new W();
        var plan = world.Plan();
        world.Fake.Files.AddDirectory(Documents);
        world.Fake.Files.AddFile(W.Journal, PlantedJournal);
        if (fileOwnedByUser)
            world.Fake.AccessControl.Set(W.Journal, W.Inheriting() with { Owner = W.OwnerSid });
        else
            world.Fake.AccessControl.Set(Path.GetDirectoryName(W.Journal)!, // the journal's path has a directory
                W.Inheriting() with { Dacl = [.. W.Inheriting().Dacl ?? [], W.Allow(W.Users, Install.Grants.GrantSpec.ModifyMask)] });
        var writes = world.Fake.Log.Writes.Count;

        var outcome = await world.RunAsync(plan, TestContext.Current.CancellationToken);

        Assert.Equal(2, outcome.Exit);
        Assert.StartsWith($"blocked: the first-install journal {W.Journal} cannot be trusted", Assert.Single(outcome.Lines), StringComparison.Ordinal);
        Assert.Equal(writes, world.Fake.Log.Writes.Count);
        Assert.NotNull(world.Machine.Files.Stat(Documents));
    }

    [Fact]
    public async Task Run_JournalDirectoryItMakes_ClosedToSystemAndAdministrators()
    {
        var world = new W();
        var plan = world.Plan();
        FailOnce(world.Fake.Log, "account create aghub", c => new OperationCanceledException($"killed at {c}"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => world.RunAsync(plan, TestContext.Current.CancellationToken));

        var acl = world.Machine.AccessControl.Read(Path.GetDirectoryName(W.Journal)!); // the journal's path has a directory
        Assert.NotNull(acl);
        Assert.Equal("S-1-5-32-544", acl.Owner);
        Assert.True(acl.Protected);
        Assert.Equal([W.Allow("S-1-5-18", W.Full), W.Allow("S-1-5-32-544", W.Full)], acl.Dacl);
    }

    [Fact]
    public async Task FinishCutRun_TargetOutsideThisRun_KeptAndNamed()
    {
        var world = new W();
        var plan = world.Plan();
        world.Fake.Files.AddDirectory(Documents);
        world.Fake.Files.AddFile(W.Journal, PlantedJournal);

        var outcome = await world.RunAsync(plan, TestContext.Current.CancellationToken);

        Assert.Equal(1, outcome.Exit);
        Assert.Contains(outcome.Lines, l => l.StartsWith($"REMAINS: directory {Documents}: not this run's own", StringComparison.Ordinal));
        Assert.DoesNotContain(outcome.Lines, l => l.StartsWith("undone:", StringComparison.Ordinal));
        Assert.NotNull(world.Machine.Files.Stat(Documents));
        Assert.NotNull(world.Machine.Files.Stat(W.Journal));
    }

    /// <summary>The write stands after the last step, the journal already gone.</summary>
    [Fact]
    public async Task FirstInstall_PathHeldOthers_CliAddedAfterTheLastStep()
    {
        var world = new W();
        world.Fake.Registry.Set(MachineEnvironment.Key, "Path", new RegistryText(RegistryTextKind.Expandable, @"%SystemRoot%;C:\a"));

        var outcome = await world.RunAsync(world.Plan(), TestContext.Current.CancellationToken);

        Assert.Equal(0, outcome.Exit);
        Assert.Equal(new RegistryText(RegistryTextKind.Expandable, $@"%SystemRoot%;C:\a;{Cli}"), world.Fake.Registry.ReadText(MachineEnvironment.Key, "Path"));
        AssertInOrder(world.Fake.Log.Calls, ["site probe", $"file delete {W.Journal}", $"registry write {MachineEnvironment.Key} Path"]);
        AssertLine(outcome.Lines, $@"CLI: {Cli}\aghub.exe, on the machine Path: open a new terminal to run aghub");
    }

    [Theory]
    [InlineData("write")]
    [InlineData("kind")]
    public async Task FirstInstall_PathWriteFails_InstallStandsAndNamesDirectory(string failure)
    {
        var world = new W();
        if (string.Equals(failure, "kind", StringComparison.Ordinal))
            world.Fake.Registry.Set(MachineEnvironment.Key, "Path", 7);
        else
            world.Fake.Log.Fail($"registry write {MachineEnvironment.Key} Path Expandable {Cli}", _ => new System.Security.SecurityException("denied"));

        var outcome = await world.RunAsync(world.Plan(), TestContext.Current.CancellationToken);

        Assert.True(outcome.Exit == 0, string.Join('\n', outcome.Lines));
        Assert.Contains(outcome.Lines, l => l.StartsWith("warning: the machine Path is not changed (", StringComparison.Ordinal) && l.EndsWith($"add {Cli} to it by hand", StringComparison.Ordinal));
        Assert.Contains(outcome.Lines, l => l.StartsWith("installed: service AgentsHub", StringComparison.Ordinal));
        Assert.NotNull(world.Machine.Services.Query(RegisteredService.Name));
        Assert.DoesNotContain("registry announce-environment", world.Fake.Log.Writes, StringComparer.Ordinal);
    }

    [Fact]
    public async Task FirstInstall_NoPath_PathNeitherReadNorWritten()
    {
        var world = new W();
        var plan = world.Plan();
        plan = plan with { Options = plan.Options with { Given = plan.Options.Given with { NoPath = true } } };

        var outcome = await world.RunAsync(plan, TestContext.Current.CancellationToken);

        Assert.Equal(0, outcome.Exit);
        Assert.DoesNotContain(world.Fake.Log.Calls, c => c.Contains(MachineEnvironment.Key, StringComparison.Ordinal));
        AssertLine(outcome.Lines, $@"CLI: {Cli}\aghub.exe; the machine Path stays as it was (-NoPath): add {Cli} to it by hand to run aghub by name");
    }

    /// <summary>What must not go on PATH fails the install before Path is touched.</summary>
    [Fact]
    public async Task FirstInstall_CliPathRefused_FailsBeforePathIsTouched()
    {
        var world = new W();
        var plan = world.Plan();
        FailOnce(world.Fake.Log, $@"cli-path check {W.DataDir}\bin\{W.Version}");

        var outcome = await world.RunAsync(plan, TestContext.Current.CancellationToken);

        Assert.Equal(1, outcome.Exit);
        Assert.DoesNotContain(world.Fake.Log.Calls, c => c.Contains(MachineEnvironment.Key, StringComparison.Ordinal));
    }

    private const string Cli = W.DataDir + @"\bin\current\cli";

    private const string Documents = W.Profile + @"\Documents";

    /// <summary>A journal that says this run made the owner's Documents folder.</summary>
    private static byte[] PlantedJournal => """
        { "version": 1, "made": [], "steps": [ { "step": "account", "done": true,
          "objects": [ { "kind": "directory", "target": "C:\\Users\\owner\\Documents", "existed": false, "before": [] } ] } ] }
        """u8.ToArray();

    private static void AssertFoundKept(W world)
    {
        Assert.Equal(W.FoundSid, world.Machine.Accounts.Find("aghub")?.Sid);
        Assert.NotNull(world.Machine.Files.Stat(W.Database));
        var own = (world.Machine.AccessControl.Read(W.QueueDir)?.Dacl ?? [])
            .Where(e => string.Equals(e.Sid, W.FoundSid, StringComparison.Ordinal)).ToList();
        Assert.Equal([W.Allow(W.FoundSid, Install.Grants.GrantSpec.ReadExecuteMask)], own);
    }

    /// <summary>
    ///     The calls the step makes between its intent and its done mark that no call before them made, so failing one hits
    ///     this step at that point and nothing earlier.
    /// </summary>
    private static async Task<IReadOnlyList<string>> OwnCallsAsync(string step, bool found, CancellationToken ct)
    {
        var reference = new W(found);
        var outcome = await reference.RunAsync(reference.Plan(), ct);
        Assert.True(outcome.Exit == 0, string.Join('\n', outcome.Lines));
        var calls = reference.Fake.Log.Calls;
        var writes = calls.Select((c, i) => (c, i)).Where(x => string.Equals(x.c, $"file write-atomic {W.Journal}", StringComparison.Ordinal))
            .Select(x => x.i).ToList();
        var index = Array.IndexOf(Steps, step);
        Assert.Equal(1 + (2 * Steps.Length), writes.Count);
        var (intent, done) = (writes[1 + (2 * index)], writes[2 + (2 * index)]);
        List<string> own = [];
        for (var i = intent + 1; i < done; i++)
            if (!calls[i].Contains(W.Journal, StringComparison.OrdinalIgnoreCase) && !calls.Take(i).Contains(calls[i], StringComparer.Ordinal))
                own.Add(calls[i]);
        Assert.True(own.Count > 0, $"step '{step}' makes no call of its own between its intent and its done mark");
        return own;
    }

    /// <summary>Throws the next time the call is made, then works again.</summary>
    private static void FailOnce(CallLog log, string call, Func<string, Exception>? failure = null)
    {
        log.Fail(call, c =>
        {
            log.Heal(c);
            return failure?.Invoke(c) ?? new InvalidOperationException($"injected failure: {c}");
        });
    }

    private static void AssertLine(IReadOnlyList<string> lines, string line)
    {
        Assert.True(lines.Any(l => string.Equals(l, line, StringComparison.Ordinal)), $"no line '{line}' in:\n{string.Join('\n', lines)}");
    }

    private static void AssertInOrder(IReadOnlyList<string> calls, IReadOnlyList<string> prefixes)
    {
        var at = -1;
        foreach (var prefix in prefixes)
        {
            var next = -1;
            for (var i = at + 1; i < calls.Count && next < 0; i++)
                if (calls[i].StartsWith(prefix, StringComparison.Ordinal))
                    next = i;
            Assert.True(next >= 0, $"'{prefix}' is not made after call {at} ({(at >= 0 ? calls[at] : "start")}):\n{string.Join('\n', calls)}");
            at = next;
        }
    }
}
