using System.Text.Json;
using System.Text.RegularExpressions;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Tests.Fakes.Plan;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.Tests.Fakes.Upgrade;

/// <summary>
///     The golden machine ready for an applied upgrade: the hub runs as process 3000, its CLI answers, the plan is the
///     planner's own for <c>--apply</c>.
/// </summary>
internal sealed partial class UpgradeWorld : IDisposable
{
    public const string Build = "1.0.0+5e6f7a8b";
    public const string BackupDir = @"D:\AgentsHubBackup";
    public const string Pipe = "agents-hub";

    public static readonly string BinDir = Path.Join(GoldenMachine.DataDir, "bin");
    public static readonly string Stage = Path.Join(BinDir, "5e6f7a8b");
    public static readonly string LiveDir = Path.Join(BinDir, GoldenMachine.LiveVersion);
    public static readonly string LiveExe = Path.Join(LiveDir, "AgentsHub.Core.exe");
    public static readonly string Journal = Path.Join(BinDir, "swap-journal.json");
    public static readonly string Database = Path.Join(GoldenMachine.DataDir, "data", "hub.db");

    private int _backups;

    public UpgradeWorld()
    {
        Fake = Golden.Fake;
        Machine = Fake.Machine;
        Hub = new HubSimulator(Fake, GoldenMachine.AccountSid);
        Fake.Processes.Add(new ProcessFacts(3000, FakeMachine.Start.AddHours(-1), LiveExe));
        Hub.Running(3000, Pipe);
        Fake.Processes.Respond = Respond;
        Data = new FakeUpgradeDatabase(Fake.Log);
        Reads = new JournalStateOnDisk(Fake);
        var planned = InstallPlanner.Plan(GoldenMachine.Inputs(new InstallOptions { Apply = true }), Machine, Golden.Seams) as Planned
                      ?? throw new InvalidOperationException("the frozen machine's apply plan does not hold");
        Plan = planned.Plan;
        Steps = new FakeUpgradeSteps(Fake, Stage, Plan.NewSettings, Build);
    }

    public GoldenMachine Golden { get; } = new();

    public FakeMachine Fake { get; }

    /// <summary>Catches up whenever the run waits.</summary>
    public HubSimulator Hub { get; }

    public InstallMachine Machine { get; }

    public FakeUpgradeDatabase Data { get; }

    public JournalStateOnDisk Reads { get; }

    public FakeUpgradeSteps Steps { get; }

    public InstallPlan Plan { get; }

    /// <summary>Null: a new verified copy in the backup directory.</summary>
    public Func<string>? BackupReply { get; set; }

    /// <summary>Runs when a failing verb answers.</summary>
    public Action? WhenAVerbFails { get; set; }

    /// <summary>The CLI verbs that exit 1.</summary>
    public HashSet<string> FailingVerbs { get; } = new(StringComparer.Ordinal);

    public UpgradeSeams Seams => new(Steps, Data, Reads, GoldenMachine.PowerShellCommands);

    public Task<UpgradeResult> RunAsync()
    {
        return Hub.DriveAsync(() => HubUpgrade.RunAsync(Plan, Machine, Seams, CancellationToken.None));
    }

    /// <summary>The registered lines now.</summary>
    public IReadOnlyList<string> Environment()
    {
        return Fake.Registry.ReadMultiString(RegisteredService.Key, "Environment") ?? [];
    }

    /// <summary>Every 32-hex id written as <c>&lt;id&gt;</c>.</summary>
    public IReadOnlyList<string> CallsFrom(int from)
    {
        return [.. Fake.Log.Calls.Skip(from).Select(WithoutIds)];
    }

    /// <summary>Every 32-hex swap or preflight id written as <c>&lt;id&gt;</c>.</summary>
    public static string WithoutIds(string text)
    {
        return Id().Replace(text, "<id>");
    }

    public void Dispose()
    {
        Reads.Dispose();
    }

    private ProcessResult Respond(ProcessRequest request)
    {
        var verb = request.Arguments.Count > 0 ? request.Arguments[0] : "";
        if (FailingVerbs.Contains(verb))
        {
            WhenAVerbFails?.Invoke();
            return new ProcessResult(1, "", $"{verb} failed", false);
        }
        return verb switch
        {
            "backup" => new ProcessResult(0, BackupReply?.Invoke() ?? NewBackup(), "", false),
            "--version" => new ProcessResult(0, request.FileName.StartsWith(Stage + "\\", StringComparison.OrdinalIgnoreCase)
                ? "aghub " + Build
                : "aghub 1.0.0+1a2b3c4d", "", false),
            "preflight" => new ProcessResult(0, HubPreflight.Verified + "\n", "", false),
            _ => new ProcessResult(0, "", "", false),
        };
    }

    private string NewBackup()
    {
        var copy = Path.Join(BackupDir, $"hub-{++_backups}.db");
        Fake.Files.AddFile(copy, new byte[64]);
        return JsonSerializer.Serialize(new Dictionary<string, object>(StringComparer.Ordinal) { ["lastVerified"] = true, ["lastPath"] = copy });
    }

    [GeneratedRegex("[0-9a-f]{32}", RegexOptions.None, 1000)]
    private static partial Regex Id();
}
