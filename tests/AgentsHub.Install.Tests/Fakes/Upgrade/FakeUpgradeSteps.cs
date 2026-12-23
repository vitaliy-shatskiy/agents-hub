using AgentsHub.Install.Grants;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.Tests.Fakes.Upgrade;

/// <summary>
///     The upgrade's feature steps on the fake machine, recorded in the call log so their order shows among the machine's
///     calls.
/// </summary>
internal sealed class FakeUpgradeSteps(FakeMachine fake, string stageDir, IReadOnlyList<string> newSettings, string build)
    : IUpgradeSteps
{
    public static readonly string[] BuildFiles =
    [
        "AgentsHub.Core.exe", "AgentsHub.Core.dll", @"cli\aghub.exe", @"cli\aghub.dll", "AgentsHub.Worker.Indexer.exe",
        "AgentsHub.Worker.Indexer.dll", @"runtimes\win-x64\native\onnxruntime.dll",
    ];

    /// <summary>Null before the grants step ran.</summary>
    public InstallLog? GrantsLog { get; private set; }

    public Task<PublishStep> PublishAsync(CancellationToken ct)
    {
        fake.Log.Write($"steps publish {stageDir}");
        LayOut(fake, stageDir, build);
        return Task.FromResult(new PublishStep(new HubRegistration(Path.Join(stageDir, "AgentsHub.Core.exe"), newSettings, stageDir),
            [$"published {stageDir}"]));
    }

    public Task<StepResult> GrantsAsync(InstallLog log, CancellationToken ct)
    {
        fake.Log.Write("steps grants");
        GrantsLog = log;
        return Task.FromResult(new StepResult([]));
    }

    public Task<StepResult> SiteAsync(HubRegistration next, CancellationToken ct)
    {
        fake.Log.Read($"steps site {next.BinPath}");
        return Task.FromResult(new StepResult(["GET http://127.0.0.1:18960/healthz = 200 ok"]));
    }

    public Task<StepResult?> GitAsync(HubRegistration next, CancellationToken ct)
    {
        return Task.FromResult<StepResult?>(null);
    }

    public string? CliPathProblem(string versionDir)
    {
        return null;
    }

    /// <summary>A version directory with every build file, stamped <paramref name="build" />.</summary>
    public static void LayOut(FakeMachine fake, string dir, string build)
    {
        foreach (var file in BuildFiles)
            fake.Files.AddFile(Path.Join(dir, file), new byte[16]);
        foreach (var dll in new[] { "AgentsHub.Core.dll", @"cli\aghub.dll", "AgentsHub.Worker.Indexer.dll" })
            fake.Files.SetProductVersion(Path.Join(dir, dll), build);
    }
}
