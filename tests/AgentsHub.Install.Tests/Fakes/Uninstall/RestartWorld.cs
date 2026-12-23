using System.Text.Json;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Restart;
using AgentsHub.Install.Tests.Fakes.Plan;

namespace AgentsHub.Install.Tests.Fakes.Uninstall;

/// <summary>
///     The golden machine arranged for the restart: its pipe served, a database copy beside the set that must stay, and a
///     hub that answers the backup call with a verified copy.
/// </summary>
internal sealed class RestartWorld
{
    public const string Pipe = "agents-hub";
    public const string BackupDir = @"D:\AgentsHubBackup";
    public const string DataDir = GoldenMachine.DataDir;
    public const string DbDir = DataDir + @"\data";
    public const string Copy = BackupDir + @"\hub-20261221-120000Z.db";
    public const string Bak = DbDir + @"\hub.db.bak";

    public RestartWorld()
    {
        Golden.Fake.Pipes.Serve(Pipe, new PipeServerFacts(GoldenMachine.AccountSid, 3000));
        Golden.Fake.Files.AddFile(Bak, [1]);
        Golden.Fake.Files.AddFile(DbDir + @"\hub.db-journal", [1]);
        Golden.Fake.Processes.Respond = BackupReply;
    }

    public GoldenMachine Golden { get; } = new();

    public FakeMachine Fake => Golden.Fake;

    /// <summary>By default a verified copy it has just written.</summary>
    public Func<ProcessRequest, ProcessResult> Backup { get; set; } = _ => Verified(Copy);

    /// <summary>Spelled out: what a wipe deletes and nothing else.</summary>
    public static IReadOnlyList<string> DatabaseSet => [DbDir + @"\hub.db", DbDir + @"\hub.db-wal", DbDir + @"\hub.db-shm", DbDir + @"\hub.db-journal"];

    public static RestartOptions Wipe(bool confirm = true, bool noBackup = false, string? aghub = null)
    {
        return new RestartOptions(true, confirm, noBackup, aghub);
    }

    public static ProcessResult Verified(string copy, bool verified = true)
    {
        return new ProcessResult(0, JsonSerializer.Serialize(new { lastVerified = verified, lastPath = copy }), "", false);
    }

    public Task<VerbRun> RunAsync(RestartOptions options)
    {
        return HubRestart.RunAsync(Fake.Machine, GoldenMachine.PowerShellCommands, options, CancellationToken.None);
    }

    /// <summary>A null <paramref name="value" /> removes the line.</summary>
    public void Setting(string name, string? value)
    {
        string[] lines =
        [
            .. Golden.Environment.Where(l => !l.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase)),
            .. value is null ? Array.Empty<string>() : [$"{name}={value}"],
        ];
        Fake.Registry.Set(RegisteredService.Key, "Environment", lines);
    }

    private ProcessResult BackupReply(ProcessRequest request)
    {
        var reply = Backup(request);
        if (reply.ExitCode == 0 && Fake.Files.Stat(Copy) is null)
            Fake.Files.AddFile(Copy, [1]);
        return reply;
    }
}
