using AgentsHub.Install.Machine;

namespace AgentsHub.Install.Publish;

/// <summary>
///     Publishes the hub into a new stage directory, built from a checkout or copied from a package. The CLI goes into cli\, the copy the elevated verbs run, where
///     only administrators can replace it; each version carries its own site, so a rollback serves the previous pages.
/// </summary>
public sealed class HubPublisher(InstallMachine machine)
{
    private const string VsWhere = "vswhere.exe";
    private const string HookExe = "aghub-hook.exe";

    /// <summary>
    ///     The stage must not exist: publishing replaces files but removes none. An expected failure removes the stage and is
    ///     <see cref="PublishRefused" />; a port failure removes it and throws.
    /// </summary>
    public async Task<PublishOutcome> PublishAsync(PublishRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (machine.Files.Stat(request.Stage) is not null)
            return new PublishRefused($"{request.Stage} exists: a build is published only into a new directory");
        machine.Files.CreateDirectory(request.Stage);
        string? reason;
        try
        {
            reason = await StepsAsync(request, ct).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            if (RemoveStage(request.Stage) is not { } left || e is OperationCanceledException)
                throw;
            throw new IOException($"{e.Message}; {left}", e);
        }

        if (reason is null)
            return new Published(request.Stage);
        return new PublishRefused(RemoveStage(request.Stage) is { } stayed ? $"{reason}; {stayed}" : reason);
    }

    private async Task<string?> StepsAsync(PublishRequest request, CancellationToken ct)
    {
        if (request.Package is { } package)
            return package.CopyTo(machine.Files, request.Stage, ct) ?? StageChecks.Problem(machine.Files, request.Stage) ??
                   StageChecks.NoServiceController(machine.Files, request.Stage);
        var tools = request.Tools ?? throw new ArgumentException("a build needs its tools", nameof(request));
        return await BuildAsync(request, tools, ct).ConfigureAwait(false) ?? StageChecks.Problem(machine.Files, request.Stage);
    }

    private async Task<string?> BuildAsync(PublishRequest request, PublishTools tools, CancellationToken ct)
    {
        // first, before the web build: aghub-hook.exe's NativeAOT link needs the MSVC toolchain, found through vswhere.exe
        if (machine.Files.Stat(Path.Combine(request.VsInstallerDir, VsWhere)) is not { IsDirectory: false })
            return $"{VsWhere} not found in {request.VsInstallerDir}: the {HookExe} NativeAOT publish needs Visual Studio or its Build Tools with the 'Desktop development with C++' workload";
        // then: a web build that fails costs no dotnet publish
        if (await WebBuild.RunAsync(machine, request.Repo, tools.Pnpm, ct).ConfigureAwait(false) is { } web)
            return web;
        foreach (var publish in DotnetPublish.Order)
        {
            var failed = await BuildRun.RunAsync(machine.Processes, tools.Dotnet,
                publish.CommandLine(request.Repo, request.Stage, request.Version), request.Repo, Environment(publish, request), publish.Name,
                ct).ConfigureAwait(false);
            if (failed is not null)
                return failed;
        }

        if (MoveHookExe(request.Stage) is { } hook)
            return hook;
        CopySite(request);
        return null;
    }

    /// <summary>Only the exe moves: the publish's pdbs and xml docs belong to libraries the CLI ships too.</summary>
    private string? MoveHookExe(string stage)
    {
        var hookPublish = Path.Combine(stage, DotnetPublish.HookPublish);
        var built = Path.Combine(hookPublish, HookExe);
        if (machine.Files.Stat(built) is not { IsDirectory: false })
            return $@"cli\{HookExe} was not published";
        machine.Files.Move(built, Path.Combine(stage, "cli", HookExe));
        machine.Files.DeleteTree(hookPublish);
        return null;
    }

    private void CopySite(PublishRequest request)
    {
        FileTree.Copy(machine.Files, WebBuild.Dist(request.Repo), Path.Combine(request.Stage, "wwwroot"));
        machine.Files.Copy(WebBuild.AtlasViewBundle(request.Repo), Path.Combine(request.Stage, "cli", "atlas-view.mjs"));
    }

    private static Dictionary<string, string?> Environment(DotnetPublish publish, PublishRequest request)
    {
        // the native link's vcvarsall.bat calls vswhere.exe by name: the VS Installer directory goes on PATH for this call only
        return publish.VsInstallerOnPath
            ? new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["PATH"] = $"{request.VsInstallerDir};{request.Path}",
            }
            : new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Null when the stage is gone.</summary>
    private string? RemoveStage(string stage)
    {
        try
        {
            if (machine.Files.Stat(stage) is not null)
                machine.Files.DeleteTree(stage);
            return null;
        }
        catch (Exception e) when (PortFailure.Is(e))
        {
            return $"the stage {stage} was not removed ({e.GetBaseException().Message.Trim()})";
        }
    }
}
