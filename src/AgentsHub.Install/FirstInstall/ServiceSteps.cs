using System.Globalization;
using AgentsHub.Install.Machine;
using AgentsHub.Install.Plan;
using AgentsHub.Install.Publish;
using AgentsHub.Install.Settings;
using AgentsHub.Install.Upgrade;

namespace AgentsHub.Install.FirstInstall;

/// <summary>
///     The build and the service: publish, the event source, the service, its start, then the agents' pipe served and owned
///     by the account. The image path is registered before the Environment value is written.
/// </summary>
internal static class ServiceSteps
{
    public const string DisplayName = "Agents Hub";
    public const string Description = "Agents Hub core: tasks, sessions and the change log behind the agents-hub pipe";
    public const string CoreExe = "AgentsHub.Core.exe";

    public static readonly FailureActions Restarts = new(
        [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(60)], TimeSpan.FromSeconds(86400));

    public static FirstInstallStep Publish { get; } = new("publish",
        run =>
        {
            run.Stage = PublishStage.For(run.Machine, Path.Join(run.Options.BinRoot, run.Options.Version));
            return [run.Directory(run.Stage)];
        },
        PublishAsync);

    public static FirstInstallStep EventSource { get; } = new("event log source",
        run => [new JournalObject(ObjectKinds.EventSource, RegisteredService.EventSource, run.Machine.EventLog.SourceExists(RegisteredService.EventSource))],
        (run, _) =>
        {
            if (!run.Machine.EventLog.SourceExists(RegisteredService.EventSource))
                run.Machine.EventLog.CreateSource(RegisteredService.EventSource, "Application");
            return Task.FromResult<string?>(null);
        });

    public static FirstInstallStep Service { get; } = new("service",
        run => [new JournalObject(ObjectKinds.Service, RegisteredService.Name, run.Machine.Services.Query(RegisteredService.Name) is not null)],
        (run, _) => Task.FromResult(Register(run)));

    public static FirstInstallStep Start { get; } = new("start",
        _ => [new JournalObject(ObjectKinds.Started, RegisteredService.Name, false)],
        (run, _) =>
        {
            run.Machine.Services.Start(RegisteredService.Name);
            return Task.FromResult<string?>(null);
        });

    public static FirstInstallStep WaitPipe { get; } = new(
        string.Create(CultureInfo.InvariantCulture, $"wait for the pipe ({HubService.StopWait.TotalSeconds} s)"), FirstInstallStep.Nothing,
        async (run, ct) =>
        {
            await new HubService(run.Machine).WaitPipeAsync(HubLines.PipeName, ct).ConfigureAwait(false);
            return null;
        });

    public static FirstInstallStep PipeOwner { get; } = new("pipe owner", FirstInstallStep.Nothing,
        async (run, ct) =>
        {
            await new HubService(run.Machine).AssertOwnerAsync(HubLines.PipeName, run.AccountSid, ct).ConfigureAwait(false);
            return null;
        });

    private static async Task<string?> PublishAsync(FirstInstallRun run, CancellationToken ct)
    {
        var r = run.Request;
        var outcome = await new HubPublisher(run.Machine)
            .PublishAsync(new PublishRequest(run.Options.Repo, run.Stage, r.Tools, r.VsInstallerDir, r.SearchPath, run.Options.Package), ct)
            .ConfigureAwait(false);
        return outcome is PublishRefused refused ? refused.Reason : null;
    }

    private static string? Register(FirstInstallRun run)
    {
        var services = run.Machine.Services;
        var name = RegisteredService.Name;
        if (services.Query(name) is not null)
            return $"service {name} exists: a first install registers a new one only";
        var definition = new ServiceDefinition(name, DisplayName, Description, Path.Join(run.Stage, CoreExe), $@".\{run.Options.Account}");
        var password = run.Password ?? throw new InvalidOperationException("the account step made no password");
        password.Pass(p => services.Create(definition, p));
        // the service manager holds its own copy now
        password.Dispose();
        run.Password = null;
        // after the registration, which clears the delayed flag; read back, since a flag that did not take must fail
        services.SetDelayedAutoStart(name);
        if (services.Query(name) is not { StartMode: ServiceStartMode.Automatic, DelayedAutoStart: true })
            return $"service {name}: its start mode is not delayed automatic after it was set";
        services.SetFailureActions(name, Restarts);
        run.Machine.Registry.WriteMultiString(RegisteredService.Key, "Environment", run.Request.Plan.NewSettings);
        return null;
    }
}
