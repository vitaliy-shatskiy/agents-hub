using AgentsHub.Install.Grants;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Settings;
using AgentsHub.Install.Tests.Fakes.Plan;
using AgentsHub.Install.Tests.Fakes.Upgrade;
using AgentsHub.Install.Upgrade;
using AgentsHub.Install.UpgradeFinish;

namespace AgentsHub.Install.Tests.Fakes.UpgradeFinish;

/// <summary>
///     <see cref="UpgradeWorld" /> planned for the given options with apply: the installed build laid out whole, the owner's
///     grant on <c>bin</c> made as an earlier run made it, and the data directory's close a reset of every entry below.
/// </summary>
internal sealed class UpgradeFinishWorld : IDisposable
{
    public const string LiveBuild = "1.0.0+1a2b3c4d";
    public const string Owner = GoldenMachine.OwnerSid;
    public const int Full = 0x1F01FF;

    public static readonly string Bin = UpgradeWorld.BinDir;
    public static readonly string Log = Path.Join(GoldenMachine.DataDir, InstallLog.FileName);
    public static readonly string Worker = Path.Join(UpgradeWorld.Stage, "AgentsHub.Worker.Indexer.exe");

    private const AceInheritance Both = AceInheritance.ObjectInherit | AceInheritance.ContainerInherit;

    /// <param name="switchOff">A switch the installed registration holds off.</param>
    public UpgradeFinishWorld(InstallOptions options, string? switchOff = null)
    {
        Upgrade = new UpgradeWorld();
        if (switchOff is not null)
            Fake.Registry.Set(RegisteredService.Key, "Environment", Upgrade.Environment()
                .Select(l => l.StartsWith(HubSwitches.Key(switchOff) + "=", StringComparison.Ordinal) ? HubSwitches.Key(switchOff) + "=false" : l).ToArray());
        var planned = InstallPlanner.Plan(GoldenMachine.Inputs(options with { Apply = true }), Machine, Upgrade.Golden.Seams) as Planned
                      ?? throw new InvalidOperationException("the frozen machine's plan for these options does not hold");
        Plan = planned.Plan;
        FakeUpgradeSteps.LayOut(Fake, UpgradeWorld.LiveDir, LiveBuild);
        Arrange(GoldenMachine.DataDir, false);
        Arrange(Bin, true);
        // the account's own directories: the first install's close grants on them again
        Arrange(Path.Join(GoldenMachine.DataDir, "data"), true);
        Arrange(Path.Join(GoldenMachine.DataDir, "secrets"), true);
        var guard = new GrantGuard(Machine, Places);
        var earlier = GrantApplier.Apply(guard, InstallLog.Read(Machine.Files, Log),
            [OwnerBinGrant.Plan(guard, GoldenMachine.DataDir, Owner, Closed)], [Owner]);
        if (earlier.Failure is { } failed)
            throw new InvalidOperationException($"the owner's grant on bin is not arranged: {failed}");
        var answer = Fake.Processes.Respond;
        Fake.Processes.Respond = request => Respond(request, answer);
    }

    public UpgradeWorld Upgrade { get; }

    public FakeMachine Fake => Upgrade.Fake;

    public InstallMachine Machine => Upgrade.Machine;

    public InstallPlan Plan { get; }

    public GrantPlaces Places { get; } = new(
        [GoldenMachine.Profile, @"C:\Users\Public", @"C:\Windows", @"C:\ProgramData", @"C:\Program Files", @"C:\Program Files (x86)"],
        [@"C:\Users", GoldenMachine.Profile]);

    public IReadOnlyList<string> Closed => OwnerBinGrant.ClosedToOwner(GoldenMachine.DataDir, UpgradeWorld.BackupDir, Plan.Options.QueueDir);

    /// <summary>Null: exit 2 with a usage line, as a build that has the verb answers with no copy.</summary>
    public ProcessResult? VerbProbeReply { get; set; }

    /// <summary>Null: exit 0.</summary>
    public ProcessResult? FindReply { get; set; }

    /// <summary>A worker starting at that moment.</summary>
    public Action? WhenFound { get; set; }

    /// <summary>Null before <c>aghub find</c> ran.</summary>
    public DateTimeOffset? FoundAt { get; private set; }

    /// <summary>Null: a reset of every entry below the data directory, done.</summary>
    public Func<string?>? Close { get; set; }

    /// <summary>Run on <see cref="UpgradeFinishSeams.Of" />, the first install's own close; <see cref="Close" /> is unused then.</summary>
    public bool RealClose { get; set; }

    public UpgradeFinishSeams Seams => RealClose
        ? UpgradeFinishSeams.Of(Upgrade.Seams, Places, Machine, Plan.Options)
        : new(Upgrade.Seams, Places, Close ?? (() =>
        {
            Machine.AccessControl.ResetBelow(GoldenMachine.DataDir);
            return null;
        }));

    public Task<UpgradeResult> RunAsync()
    {
        return Upgrade.Hub.DriveAsync(() => UpgradeApply.RunAsync(Plan, Machine, Seams, CancellationToken.None));
    }

    public int LoggedRows(string path)
    {
        return InstallLog.Read(Machine.Files, Log).Rows.Count(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose()
    {
        Upgrade.Dispose();
    }

    /// <summary>The data directory closed by its own entries, or a directory below it inheriting them.</summary>
    private void Arrange(string path, bool inherited)
    {
        var flags = inherited ? Both | AceInheritance.Inherited : Both;
        Fake.AccessControl.Set(path, new SecurityFacts(WellKnownSids.Administrators, !inherited,
        [
            new AccessEntry(WellKnownSids.LocalSystem, AceKind.Allow, Full, flags),
            new AccessEntry(WellKnownSids.Administrators, AceKind.Allow, Full, flags),
            new AccessEntry(GoldenMachine.AccountSid, AceKind.Allow, GrantSpec.ReadExecuteMask, flags),
        ], "O:BA"));
    }

    private ProcessResult Respond(ProcessRequest request, Func<ProcessRequest, ProcessResult> answer)
    {
        if (request.Arguments is ["preflight"])
            return VerbProbeReply ?? new ProcessResult(2, "", "preflight: --data <copy> is required", false);
        if (request.Arguments is not ["find", ..])
            return answer(request);
        FoundAt = Fake.Time.GetUtcNow();
        WhenFound?.Invoke();
        return FindReply ?? new ProcessResult(0, "", "", false);
    }
}
