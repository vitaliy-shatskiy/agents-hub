namespace AgentsHub.Install.FirstInstall;

/// <summary>The first install's steps in run order; a new step is one row here.</summary>
internal static class FirstInstallSteps
{
    public static IReadOnlyList<FirstInstallStep> Order { get; } =
    [
        AccountSteps.Account,
        AccountSteps.AccountRights,
        DirectorySteps.Data,
        DirectorySteps.Backup,
        DirectorySteps.Queue,
        DirectorySteps.HookJournal,
        ServiceSteps.Publish,
        ServiceSteps.EventSource,
        ServiceSteps.Service,
        ServiceSteps.Start,
        ServiceSteps.WaitPipe,
        ServiceSteps.PipeOwner,
        LinkStep.Step,
        GrantStep.Step,
        SiteStep.Step,
    ];
}
